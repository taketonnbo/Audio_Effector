using System;
using System.ComponentModel;
using System.Windows;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// 外部デバイス管理ダイアログ
/// </summary>
public partial class DeviceManagerDialog : Window
{
    private readonly IDialogService _dialogService;

    /// <summary>
    /// ViewModelを使用してインスタンスを初期化します
    /// </summary>
    /// <param name="viewModel">デバイス管理用ViewModel</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    public DeviceManagerDialog(DeviceManagerViewModel viewModel, IDialogService? dialogService = null)
    {
        InitializeComponent();
        WindowThemeHelper.EnableTitleBarTheme(this);
        DataContext = viewModel;
        _dialogService = dialogService
            ?? App.ServiceProvider?.GetService<IDialogService>()
            ?? new DialogService();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        this.Close();
    }

    /// <summary>
    /// ダイアログを閉じる前に、逆転送実行中であれば確認のうえ安全にキャンセルします
    /// </summary>
    /// <param name="e">キャンセル可能なイベントデータ</param>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (DataContext is DeviceManagerViewModel vm && vm.IsImporting)
        {
            bool shouldClose = _dialogService.ShowConfirmation(
                "現在、接続機器から PC への楽曲取り込みを実行中です。中止してダイアログを閉じますか？",
                "取り込み中止の確認",
                DialogIcon.Warning,
                DialogButtons.YesNo,
                isDestructive: true);
            if (!shouldClose)
            {
                e.Cancel = true;
                return;
            }

            vm.CancelImport(suppressResultDialog: true);
        }

        base.OnClosing(e);
    }

    /// <summary>
    /// ダイアログが閉じた際に ViewModel のリソースを解放します
    /// </summary>
    /// <param name="e">イベントデータ</param>
    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        (DataContext as DeviceManagerViewModel)?.Dispose();
    }
}
