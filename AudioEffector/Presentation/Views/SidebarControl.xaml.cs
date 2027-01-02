using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
    public const double ExpandedWidth = 232.0;

    private static readonly Duration WidthAnimationDuration = new(TimeSpan.FromMilliseconds(200));
    private static readonly Duration AccordionExpandDuration = new(TimeSpan.FromMilliseconds(180));
    private static readonly Duration AccordionCollapseDuration = new(TimeSpan.FromMilliseconds(150));
    private static readonly Duration ChevronAnimationDuration = new(TimeSpan.FromMilliseconds(180));
    private bool _isSyncingMode;
    private int _accordionAnimationVersion;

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
    /// 左サイドバーを常時展開状態（232px）で固定表示するかどうかを取得または設定します
    /// </summary>
    public bool IsPinned
    {
        get => (bool)GetValue(IsPinnedProperty);
        set => SetValue(IsPinnedProperty, value);
    }

    /// <summary>
    /// <see cref="IsPlaylistsExpanded"/> 依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty IsPlaylistsExpandedProperty = DependencyProperty.Register(
        nameof(IsPlaylistsExpanded),
        typeof(bool),
        typeof(SidebarControl),
        new PropertyMetadata(false, OnIsPlaylistsExpandedChanged));

    /// <summary>
    /// 「プレイリスト」配下のインデント子項目を展開表示するかどうかを取得または設定します
    /// </summary>
    public bool IsPlaylistsExpanded
    {
        get => (bool)GetValue(IsPlaylistsExpandedProperty);
        set => SetValue(IsPlaylistsExpandedProperty, value);
    }

    private static readonly DependencyPropertyKey IsSidebarExpandedPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsSidebarExpanded),
        typeof(bool),
        typeof(SidebarControl),
        new PropertyMetadata(false));

    /// <summary>
    /// <see cref="IsSidebarExpanded"/> 読み取り専用依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty IsSidebarExpandedProperty = IsSidebarExpandedPropertyKey.DependencyProperty;

    /// <summary>
    /// 現在サイドバーが展開幅（232px）で表示されているかどうかを取得します
    /// </summary>
    public bool IsSidebarExpanded => (bool)GetValue(IsSidebarExpandedProperty);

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

    private static void OnIsPlaylistsExpandedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SidebarControl sidebar)
        {
            sidebar.UpdatePlaylistsAccordion(animate: sidebar.IsLoaded && sidebar.IsSidebarExpanded);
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

        SetValue(IsSidebarExpandedPropertyKey, shouldExpand);

        if (!animate)
        {
            RootBorder.BeginAnimation(FrameworkElement.WidthProperty, null);
            RootBorder.Width = targetWidth;
        }
        else
        {
            var animation = new DoubleAnimation
            {
                To = targetWidth,
                Duration = WidthAnimationDuration,
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            RootBorder.BeginAnimation(FrameworkElement.WidthProperty, animation);
        }

        // 格納時（50px）は子項目を即座に非表示化し、レイアウト崩れ・誤クリックを防ぐ
        UpdatePlaylistsAccordion(animate: animate && shouldExpand);
    }

    private void UpdatePlaylistsAccordion(bool animate)
    {
        bool showChildren = IsSidebarExpanded && IsPlaylistsExpanded;
        double targetAngle = IsPlaylistsExpanded ? 90.0 : 0.0;
        int currentVersion = ++_accordionAnimationVersion;

        if (!animate)
        {
            PlaylistsChevronRotateTransform.BeginAnimation(RotateTransform.AngleProperty, null);
            PlaylistsChevronRotateTransform.Angle = targetAngle;

            PlaylistsAccordionScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            PlaylistsAccordionContainer.BeginAnimation(OpacityProperty, null);
            PlaylistsAccordionScale.ScaleY = showChildren ? 1.0 : 0.0;
            PlaylistsAccordionContainer.Opacity = showChildren ? 1.0 : 0.0;
            PlaylistsAccordionContainer.Visibility = showChildren ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        var chevronAnimation = new DoubleAnimation
        {
            To = targetAngle,
            Duration = ChevronAnimationDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        PlaylistsChevronRotateTransform.BeginAnimation(RotateTransform.AngleProperty, chevronAnimation);

        if (showChildren)
        {
            PlaylistsAccordionContainer.Visibility = Visibility.Visible;
            var expandScale = new DoubleAnimation
            {
                To = 1.0,
                Duration = AccordionExpandDuration,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var expandOpacity = new DoubleAnimation
            {
                To = 1.0,
                Duration = AccordionExpandDuration,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            PlaylistsAccordionScale.BeginAnimation(ScaleTransform.ScaleYProperty, expandScale);
            PlaylistsAccordionContainer.BeginAnimation(OpacityProperty, expandOpacity);
        }
        else
        {
            var collapseScale = new DoubleAnimation
            {
                To = 0.0,
                Duration = AccordionCollapseDuration,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            var collapseOpacity = new DoubleAnimation
            {
                To = 0.0,
                Duration = AccordionCollapseDuration,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            collapseScale.Completed += (_, _) =>
            {
                if (_accordionAnimationVersion == currentVersion && !(IsSidebarExpanded && IsPlaylistsExpanded))
                {
                    PlaylistsAccordionContainer.Visibility = Visibility.Collapsed;
                }
            };
            PlaylistsAccordionScale.BeginAnimation(ScaleTransform.ScaleYProperty, collapseScale);
            PlaylistsAccordionContainer.BeginAnimation(OpacityProperty, collapseOpacity);
        }
    }
}
