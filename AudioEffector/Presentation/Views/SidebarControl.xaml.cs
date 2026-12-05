using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using AudioEffector.Presentation.Settings;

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
    private bool _isSyncingMode;

    /// <summary>
    /// <see cref="DisplayMode"/> 依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty DisplayModeProperty = DependencyProperty.Register(
        nameof(DisplayMode),
        typeof(SidebarDisplayMode),
        typeof(SidebarControl),
        new PropertyMetadata(SidebarDisplayMode.AutoExpand, OnDisplayModeChanged));

    /// <summary>
    /// 左サイドバーの表示・固定モード（自動展開 / 常時展開 / 常時閉）を取得または設定します
    /// </summary>
    public SidebarDisplayMode DisplayMode
    {
        get => (SidebarDisplayMode)GetValue(DisplayModeProperty);
        set => SetValue(DisplayModeProperty, value);
    }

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

    private static void OnDisplayModeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SidebarControl sidebar)
        {
            if (!sidebar._isSyncingMode)
            {
                sidebar._isSyncingMode = true;
                try
                {
                    bool shouldPin = sidebar.DisplayMode == SidebarDisplayMode.PinnedExpanded;
                    if (sidebar.IsPinned != shouldPin)
                    {
                        sidebar.SetCurrentValue(IsPinnedProperty, shouldPin);
                    }
                }
                finally
                {
                    sidebar._isSyncingMode = false;
                }
            }

            sidebar.UpdateSidebarWidth(animate: sidebar.IsLoaded);
        }
    }

    private static void OnIsPinnedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SidebarControl sidebar)
        {
            if (!sidebar._isSyncingMode)
            {
                sidebar._isSyncingMode = true;
                try
                {
                    if (sidebar.IsPinned)
                    {
                        if (sidebar.DisplayMode != SidebarDisplayMode.PinnedExpanded)
                        {
                            sidebar.SetCurrentValue(DisplayModeProperty, SidebarDisplayMode.PinnedExpanded);
                        }
                    }
                    else if (sidebar.DisplayMode == SidebarDisplayMode.PinnedExpanded)
                    {
                        sidebar.SetCurrentValue(DisplayModeProperty, SidebarDisplayMode.AutoExpand);
                    }
                }
                finally
                {
                    sidebar._isSyncingMode = false;
                }
            }

            sidebar.UpdateSidebarWidth(animate: sidebar.IsLoaded);
        }
    }

    private void SidebarControl_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateSidebarWidth(animate: false);
    }

    private void RootBorder_MouseEnter(object sender, MouseEventArgs e)
    {
        if (DisplayMode == SidebarDisplayMode.AutoExpand)
        {
            UpdateSidebarWidth(animate: IsLoaded, isHovered: true);
        }
    }

    private void RootBorder_MouseLeave(object sender, MouseEventArgs e)
    {
        if (DisplayMode == SidebarDisplayMode.AutoExpand)
        {
            UpdateSidebarWidth(animate: IsLoaded, isHovered: false);
        }
    }

    private void UpdateSidebarWidth(bool animate, bool? isHovered = null)
    {
        bool shouldExpand = DisplayMode switch
        {
            SidebarDisplayMode.PinnedExpanded => true,
            SidebarDisplayMode.PinnedCollapsed => false,
            _ => isHovered ?? RootBorder.IsMouseOver
        };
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
