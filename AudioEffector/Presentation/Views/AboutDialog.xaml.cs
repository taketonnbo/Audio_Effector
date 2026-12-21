using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// アプリケーションのバージョン情報・ライセンス（LICENSE）・サードパーティ通知（THIRD-PARTY-NOTICES.md）を
/// テーマ準拠で表示する専用ダイアログ
/// </summary>
public partial class AboutDialog : Window
{
    private static readonly SolidColorBrush ErrorFeedbackBrush = CreateFrozenBrush(0xE5, 0x3E, 0x3E);

    private readonly AboutDialogViewModel _viewModel;

    /// <summary>
    /// 既定のアプリ情報およびライセンス通知を用いてダイアログを初期化します
    /// </summary>
    /// <param name="toastService">バージョン情報コピー時のフィードバック用トースト通知サービス（任意）</param>
    public AboutDialog(IToastService? toastService = null)
        : this(new AboutDialogViewModel(toastService))
    {
    }

    /// <summary>
    /// 指定された ViewModel を用いてダイアログを初期化します
    /// </summary>
    /// <param name="viewModel">表示データを保持する ViewModel</param>
    internal AboutDialog(AboutDialogViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

        InitializeComponent();
        WindowThemeHelper.EnableTitleBarTheme(this);
        DataContext = _viewModel;

        Loaded += AboutDialog_Loaded;
    }

    private void AboutDialog_Loaded(object sender, RoutedEventArgs e)
    {
        _ = CloseButton.Focus();
        Keyboard.Focus(CloseButton);
    }

    private void CopyVersionButton_Click(object sender, RoutedEventArgs e)
    {
        bool copied = _viewModel.TryCopyVersionInfo();
        ShowFeedback(
            copied ? AboutDialogViewModel.CopySuccessMessage : AboutDialogViewModel.CopyFailureMessage,
            isError: !copied);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        TryCloseDialog();
    }

    private void ShowFeedback(string message, bool isError)
    {
        ActionFeedbackTextBlock.Text = message;
        ActionFeedbackTextBlock.Visibility = Visibility.Visible;

        if (isError)
        {
            ActionFeedbackTextBlock.Foreground = ErrorFeedbackBrush;
        }
        else
        {
            ActionFeedbackTextBlock.SetResourceReference(TextBlock.ForegroundProperty, "NeonCyanBrush");
        }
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

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
