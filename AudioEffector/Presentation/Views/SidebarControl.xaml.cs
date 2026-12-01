using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// ナビゲーションサイドバーを表示するコントロール
/// </summary>
public partial class SidebarControl : UserControl
{
    /// <summary>
    /// 格納時のサイドバー幅（DIP）
    /// </summary>
    public const double CollapsedWidth = 50.0;

    /// <summary>
    /// 展開時・固定表示時のサイドバー幅（DIP）
    /// </summary>
    public const double ExpandedWidth = 200.0;

    private static readonly Duration WidthAnimationDuration = new(TimeSpan.FromMilliseconds(200));

    /// <summary>
    /// <see cref="IsPinned"/> 依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty IsPinnedProperty = DependencyProperty.Register(
        nameof(IsPinned),
        typeof(bool),
        typeof(SidebarControl),
        new PropertyMetadata(false, OnIsPinnedChanged));

    /// <summary>
    /// 左サイドバーを常時展開状態（200px）で固定表示するかどうかを取得または設定します
    /// </summary>
    public bool IsPinned
    {
        get => (bool)GetValue(IsPinnedProperty);
        set => SetValue(IsPinnedProperty, value);
    }

    /// <summary>
    /// インスタンスを初期化します
    /// </summary>
    public SidebarControl()
    {
        InitializeComponent();
        Loaded += SidebarControl_Loaded;
    }

    private static void OnIsPinnedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SidebarControl sidebar)
        {
            sidebar.UpdateSidebarWidth(animate: sidebar.IsLoaded);
        }
    }

    private void SidebarControl_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateSidebarWidth(animate: false);
    }

    private void RootBorder_MouseEnter(object sender, MouseEventArgs e)
    {
        if (!IsPinned)
        {
            UpdateSidebarWidth(animate: IsLoaded, isHovered: true);
        }
    }

    private void RootBorder_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!IsPinned)
        {
            UpdateSidebarWidth(animate: IsLoaded, isHovered: false);
        }
    }

    private void UpdateSidebarWidth(bool animate, bool? isHovered = null)
    {
        bool shouldExpand = IsPinned || (isHovered ?? RootBorder.IsMouseOver);
        double targetWidth = shouldExpand ? ExpandedWidth : CollapsedWidth;

        if (!animate)
        {
            RootBorder.BeginAnimation(FrameworkElement.WidthProperty, null);
            RootBorder.Width = targetWidth;
            return;
        }

        var animation = new DoubleAnimation
        {
            To = targetWidth,
            Duration = WidthAnimationDuration,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        RootBorder.BeginAnimation(FrameworkElement.WidthProperty, animation);
    }
}
