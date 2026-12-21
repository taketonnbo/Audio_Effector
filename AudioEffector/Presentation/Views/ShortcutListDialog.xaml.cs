using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// 現在のカスタムショートカット割り当ておよびアプリ標準ショートカットを一覧表示する専用ダイアログ
/// </summary>
public partial class ShortcutListDialog : Window
{
    private readonly ShortcutListDialogViewModel _viewModel;

    /// <summary>
    /// 「ショートカット設定を開く...」ボタンが押下されて設定画面への遷移が要求されたかどうかを取得します
    /// </summary>
    public bool OpenShortcutSettingsRequested => _viewModel.OpenShortcutSettingsRequested;

    /// <summary>
    /// UI 設定サービスから現在のショートカット設定を読み込んでダイアログを初期化します
    /// </summary>
    /// <param name="uiSettingsService">UI 設定サービス（任意）</param>
    public ShortcutListDialog(IUiSettingsService? uiSettingsService = null)
        : this(new ShortcutListDialogViewModel(uiSettingsService))
    {
    }

    /// <summary>
    /// 指定された ViewModel を用いてダイアログを初期化します
    /// </summary>
    /// <param name="viewModel">ショートカット一覧を保持する ViewModel</param>
    internal ShortcutListDialog(ShortcutListDialogViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

        InitializeComponent();
        WindowThemeHelper.EnableTitleBarTheme(this);
        DataContext = _viewModel;

        _viewModel.CloseRequested += OnCloseRequested;
        Loaded += ShortcutListDialog_Loaded;
    }

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        _viewModel.CloseRequested -= OnCloseRequested;
        base.OnClosed(e);
    }

    private void ShortcutListDialog_Loaded(object sender, RoutedEventArgs e)
    {
        _ = CloseButton.Focus();
        Keyboard.Focus(CloseButton);
    }

    private void OnCloseRequested(object? sender, EventArgs e)
    {
        TryCloseDialog();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        TryCloseDialog();
    }

    private void TryCloseDialog()
    {
        if (ComponentDispatcher.IsThreadModal)
        {
            DialogResult = true;
        }
        else
        {
            Close();
        }
    }
}
