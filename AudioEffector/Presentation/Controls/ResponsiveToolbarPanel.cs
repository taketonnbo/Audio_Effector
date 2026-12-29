using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace AudioEffector.Presentation.Controls;

/// <summary>
/// 先頭要素（操作ボタン群）と 2 番目の要素（検索欄等）を、利用可能幅に応じて
/// 1 行配置（左寄せ＋右寄せ）と 2 段配置（上段＋下段左寄せ）で自動切替するパネルです。
/// </summary>
public class ResponsiveToolbarPanel : Panel
{
    private double _primaryNaturalWidth;

    /// <summary>
    /// 1 行配置時の先頭要素と 2 番目要素の水平間隔（px）を識別する依存関係プロパティ。
    /// </summary>
    public static readonly DependencyProperty HorizontalSpacingProperty =
        DependencyProperty.Register(
            nameof(HorizontalSpacing),
            typeof(double),
            typeof(ResponsiveToolbarPanel),
            new FrameworkPropertyMetadata(12.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>
    /// 2 段配置時の上段と下段の垂直間隔（px）を識別する依存関係プロパティ。
    /// </summary>
    public static readonly DependencyProperty VerticalSpacingProperty =
        DependencyProperty.Register(
            nameof(VerticalSpacing),
            typeof(double),
            typeof(ResponsiveToolbarPanel),
            new FrameworkPropertyMetadata(8.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>
    /// 1 行配置時の先頭要素と 2 番目要素の水平間隔（px）を取得または設定します。
    /// </summary>
    public double HorizontalSpacing
    {
        get => (double)GetValue(HorizontalSpacingProperty);
        set => SetValue(HorizontalSpacingProperty, value);
    }

    /// <summary>
    /// 2 段配置時の上段と下段の垂直間隔（px）を取得または設定します。
    /// </summary>
    public double VerticalSpacing
    {
        get => (double)GetValue(VerticalSpacingProperty);
        set => SetValue(VerticalSpacingProperty, value);
    }

    /// <summary>
    /// 現在の配置が 2 段折り返し状態かどうかを示す値を取得します。
    /// </summary>
    public bool IsWrapped { get; private set; }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        var visibleChildren = GetVisibleChildren();
        if (visibleChildren.Count == 0)
        {
            _primaryNaturalWidth = 0.0;
            IsWrapped = false;
            return default;
        }

        if (visibleChildren.Count == 1)
        {
            var single = visibleChildren[0];
            single.Measure(availableSize);
            _primaryNaturalWidth = single.DesiredSize.Width;
            IsWrapped = false;
            return single.DesiredSize;
        }

        double hSpacing = SanitizeSpacing(HorizontalSpacing);
        double vSpacing = SanitizeSpacing(VerticalSpacing);
        double availableWidth = availableSize.Width;
        bool hasFiniteWidth = double.IsFinite(availableWidth);

        var primary = visibleChildren[0];
        var secondary = visibleChildren[1];

        double secondaryMinWidth = GetEffectiveMinWidth(secondary);
        double secondaryMaxWidth = GetEffectiveMaxWidth(secondary);

        primary.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        _primaryNaturalWidth = primary.DesiredSize.Width;

        bool canFitSingleRow = !hasFiniteWidth || (_primaryNaturalWidth + hSpacing + secondaryMinWidth <= availableWidth);
        IsWrapped = !canFitSingleRow;

        if (canFitSingleRow)
        {
            double remainingWidth = hasFiniteWidth
                ? Math.Max(0.0, availableWidth - _primaryNaturalWidth - hSpacing)
                : double.PositiveInfinity;
            double secondaryMeasureWidth = hasFiniteWidth
                ? Math.Min(remainingWidth, secondaryMaxWidth)
                : secondaryMaxWidth;

            secondary.Measure(new Size(secondaryMeasureWidth, availableSize.Height));

            double secondaryWidth = ResolveSingleRowSecondaryWidth(secondary, remainingWidth, secondaryMinWidth, secondaryMaxWidth);
            double desiredWidth = hasFiniteWidth
                ? availableWidth
                : _primaryNaturalWidth + hSpacing + secondaryWidth;
            double desiredHeight = Math.Max(primary.DesiredSize.Height, secondary.DesiredSize.Height);
            return new Size(desiredWidth, desiredHeight);
        }

        double constrainedWidth = Math.Max(0.0, availableWidth);
        primary.Measure(new Size(constrainedWidth, availableSize.Height));

        double wrappedSecondaryWidth = Math.Min(constrainedWidth, secondaryMaxWidth);
        secondary.Measure(new Size(wrappedSecondaryWidth, availableSize.Height));

        double wrappedHeight = primary.DesiredSize.Height + vSpacing + secondary.DesiredSize.Height;
        return new Size(constrainedWidth, wrappedHeight);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        var visibleChildren = GetVisibleChildren();
        if (visibleChildren.Count == 0)
        {
            IsWrapped = false;
            return finalSize;
        }

        if (visibleChildren.Count == 1)
        {
            var single = visibleChildren[0];
            single.Arrange(new Rect(0.0, 0.0, finalSize.Width, finalSize.Height));
            IsWrapped = false;
            return finalSize;
        }

        double hSpacing = SanitizeSpacing(HorizontalSpacing);
        double vSpacing = SanitizeSpacing(VerticalSpacing);
        double finalWidth = Math.Max(0.0, finalSize.Width);

        var primary = visibleChildren[0];
        var secondary = visibleChildren[1];

        double secondaryMinWidth = GetEffectiveMinWidth(secondary);
        double secondaryMaxWidth = GetEffectiveMaxWidth(secondary);

        bool canFitSingleRow = _primaryNaturalWidth + hSpacing + secondaryMinWidth <= finalWidth;
        IsWrapped = !canFitSingleRow;

        if (canFitSingleRow)
        {
            double primaryWidth = Math.Min(_primaryNaturalWidth, finalWidth);
            double remainingWidth = Math.Max(0.0, finalWidth - primaryWidth - hSpacing);
            double secondaryWidth = ResolveSingleRowSecondaryWidth(secondary, remainingWidth, secondaryMinWidth, secondaryMaxWidth);

            double rowHeight = Math.Max(finalSize.Height, Math.Max(primary.DesiredSize.Height, secondary.DesiredSize.Height));
            double primaryY = Math.Max(0.0, (rowHeight - primary.DesiredSize.Height) / 2.0);
            double secondaryY = Math.Max(0.0, (rowHeight - secondary.DesiredSize.Height) / 2.0);

            primary.Arrange(new Rect(0.0, primaryY, primaryWidth, primary.DesiredSize.Height));
            secondary.Arrange(new Rect(Math.Max(0.0, finalWidth - secondaryWidth), secondaryY, secondaryWidth, secondary.DesiredSize.Height));
        }
        else
        {
            double primaryHeight = primary.DesiredSize.Height;
            double secondaryHeight = secondary.DesiredSize.Height;
            double primaryWidth = Math.Min(finalWidth, primary.DesiredSize.Width);
            double secondaryWidth = Math.Min(finalWidth, secondaryMaxWidth);

            primary.Arrange(new Rect(0.0, 0.0, primaryWidth, primaryHeight));
            secondary.Arrange(new Rect(0.0, primaryHeight + vSpacing, secondaryWidth, secondaryHeight));
        }

        return finalSize;
    }

    private List<UIElement> GetVisibleChildren()
    {
        var result = new List<UIElement>(InternalChildren.Count);
        foreach (UIElement child in InternalChildren)
        {
            if (child != null && child.Visibility != Visibility.Collapsed)
            {
                result.Add(child);
            }
        }

        return result;
    }

    private static double SanitizeSpacing(double value) =>
        !double.IsFinite(value) || value < 0.0 ? 0.0 : value;

    private static double GetEffectiveMinWidth(UIElement element)
    {
        if (element is FrameworkElement fe)
        {
            if (double.IsFinite(fe.Width) && fe.Width >= 0.0)
            {
                return fe.Width;
            }

            double minWidth = double.IsFinite(fe.MinWidth) && fe.MinWidth > 0.0 ? fe.MinWidth : 0.0;
            double maxWidth = GetEffectiveMaxWidth(element);
            return Math.Min(minWidth, maxWidth);
        }

        return 0.0;
    }

    private static double GetEffectiveMaxWidth(UIElement element)
    {
        if (element is FrameworkElement fe)
        {
            if (double.IsFinite(fe.Width) && fe.Width >= 0.0)
            {
                return fe.Width;
            }

            if (double.IsFinite(fe.MaxWidth) && fe.MaxWidth >= 0.0)
            {
                return fe.MaxWidth;
            }
        }

        return double.PositiveInfinity;
    }

    private static double ResolveSingleRowSecondaryWidth(
        UIElement secondary,
        double remainingWidth,
        double minWidth,
        double maxWidth)
    {
        if (!double.IsFinite(remainingWidth))
        {
            return double.IsFinite(maxWidth) ? maxWidth : secondary.DesiredSize.Width;
        }

        if (double.IsFinite(maxWidth))
        {
            double clamped = Math.Clamp(remainingWidth, minWidth, maxWidth);
            return Math.Min(clamped, remainingWidth);
        }

        return Math.Min(remainingWidth, Math.Max(minWidth, secondary.DesiredSize.Width));
    }
}
