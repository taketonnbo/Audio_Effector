using System;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// 設定画面ダイアログ
/// </summary>
public partial class SettingsDialog : Window
{
    /// <summary>
    /// ViewModelを指定してインスタンスを初期化します
    /// </summary>
    /// <param name="viewModel">設定画面用ViewModel</param>
    public SettingsDialog(SettingsViewModel viewModel)
    {
        InitializeComponent();
        WindowThemeHelper.EnableTitleBarTheme(this);
        DataContext = viewModel;
    }

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is SettingsViewModel viewModel)
        {
            viewModel.FlushPendingTabBackgroundSave();
            viewModel.FlushPendingShuffleSettingsSave();
            viewModel.DetachExternalSubscriptions();
        }

        base.OnClosed(e);
    }

    private void CategoryListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        CloseOpenHelpPopups();
        SettingsContentScrollViewer?.ScrollToTop();
    }

    private void SettingsContentScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (Math.Abs(e.VerticalChange) > 0.0 || Math.Abs(e.HorizontalChange) > 0.0)
        {
            CloseOpenHelpPopups();
        }
    }

    private void CloseOpenHelpPopups()
    {
        McpLaunchModeHelpButton?.ClosePopup();
        AppearanceBackgroundHelpButton?.ClosePopup();
        AudioDeviceHelpButton?.ClosePopup();
        ShuffleAffinityHelpButton?.ClosePopup();
        GlobalShortcutsHelpButton?.ClosePopup();
        DataDirectoryHelpButton?.ClosePopup();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
