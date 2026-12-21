using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Resources;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// アプリケーションのバージョン情報・ライセンス（LICENSE）・サードパーティ通知（THIRD-PARTY-NOTICES.md）を
/// テーマ準拠で表示する専用ダイアログ
/// </summary>
public partial class AboutDialog : Window
{
    private const string AppIconPackUri = "pack://application:,,,/AudioEffector;component/Audio_Effector_icon_1.0.1.ico";
    private static readonly object IconCacheLock = new();
    private static ImageSource? _cachedHighResolutionAppIcon;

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
        AppIconImage.Source = LoadHighResolutionAppIcon();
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
            ActionFeedbackTextBlock.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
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

    /// <summary>
    /// マルチサイズ ICO から最大解像度フレーム（256x256 等）を選択し、高 DPI でも鮮明に表示できる <see cref="ImageSource"/> を返します
    /// </summary>
    /// <returns>最大解像度の frozen <see cref="ImageSource"/>（取得不可時は <see langword="null"/>）</returns>
    internal static ImageSource? LoadHighResolutionAppIcon()
    {
        lock (IconCacheLock)
        {
            if (_cachedHighResolutionAppIcon != null)
            {
                return _cachedHighResolutionAppIcon;
            }

            try
            {
                var uri = new Uri(AppIconPackUri, UriKind.Absolute);
                StreamResourceInfo? resourceInfo = System.Windows.Application.GetResourceStream(uri);
                if (resourceInfo?.Stream == null)
                {
                    return null;
                }

                using Stream iconStream = resourceInfo.Stream;
                var decoder = new IconBitmapDecoder(
                    iconStream,
                    BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.OnLoad);

                BitmapFrame? largestFrame = decoder.Frames
                    .OrderByDescending(f => f.PixelWidth * f.PixelHeight)
                    .FirstOrDefault();
                if (largestFrame == null)
                {
                    return null;
                }

                ImageSource result = largestFrame;
                if (result.CanFreeze)
                {
                    result.Freeze();
                }

                _cachedHighResolutionAppIcon = result;
                return result;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or UriFormatException)
            {
                return null;
            }
        }
    }
}
