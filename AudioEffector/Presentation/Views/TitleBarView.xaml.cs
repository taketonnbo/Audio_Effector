using System;
using System.Windows;
using System.Windows.Controls;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// IDE 風の 3 ゾーン構成（左メニュー領域・中央コマンドセンター領域・右拡張＆ウィンドウ操作領域）を提供するカスタムタイトルバー
/// </summary>
public partial class TitleBarView : UserControl
{
    /// <summary>
    /// 検索ボタンの実幅がこの値未満のとき、フル文言から短縮表示（検索...）へ切り替える閾値（px）
    /// </summary>
    private const double CompactSearchPromptWidthThreshold = 230.0;

    /// <summary>
    /// 最小化ボタンがクリックされたときに発生します
    /// </summary>
    public event EventHandler? MinimizeRequested;

    /// <summary>
    /// 最大化／元に戻すボタンがクリックされたときに発生します
    /// </summary>
    public event EventHandler? MaximizeRestoreRequested;

    /// <summary>
    /// 閉じるボタンがクリックされたときに発生します
    /// </summary>
    public event EventHandler? CloseRequested;

    /// <summary>
    /// <see cref="TitleBarView"/> の新しいインスタンスを初期化します
    /// </summary>
    public TitleBarView()
    {
        InitializeComponent();
    }

    private void CommandCenterTriggerButton_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateCommandCenterPromptVisibility(e.NewSize.Width);
    }

    private void UpdateCommandCenterPromptVisibility(double triggerWidth)
    {
        bool useCompact = triggerWidth < CompactSearchPromptWidthThreshold;
        Visibility fullVisibility = useCompact ? Visibility.Collapsed : Visibility.Visible;
        Visibility compactVisibility = useCompact ? Visibility.Visible : Visibility.Collapsed;

        if (FullSearchPromptPanel.Visibility != fullVisibility)
        {
            FullSearchPromptPanel.Visibility = fullVisibility;
        }

        if (CompactSearchPromptTextBlock.Visibility != compactVisibility)
        {
            CompactSearchPromptTextBlock.Visibility = compactVisibility;
        }
    }

    private void TitleBarMinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        if (MinimizeRequested != null)
        {
            MinimizeRequested.Invoke(this, EventArgs.Empty);
            return;
        }

        Window? ownerWindow = Window.GetWindow(this);
        if (ownerWindow != null)
        {
            SystemCommands.MinimizeWindow(ownerWindow);
        }
    }

    private void TitleBarMaximizeButton_Click(object sender, RoutedEventArgs e)
    {
        if (MaximizeRestoreRequested != null)
        {
            MaximizeRestoreRequested.Invoke(this, EventArgs.Empty);
            return;
        }

        Window? ownerWindow = Window.GetWindow(this);
        if (ownerWindow == null)
        {
            return;
        }

        if (ownerWindow.WindowState == WindowState.Maximized)
        {
            SystemCommands.RestoreWindow(ownerWindow);
        }
        else
        {
            SystemCommands.MaximizeWindow(ownerWindow);
        }
    }

    private void TitleBarCloseButton_Click(object sender, RoutedEventArgs e)
    {
        if (CloseRequested != null)
        {
            CloseRequested.Invoke(this, EventArgs.Empty);
            return;
        }

        Window? ownerWindow = Window.GetWindow(this);
        if (ownerWindow != null)
        {
            SystemCommands.CloseWindow(ownerWindow);
        }
    }
}
