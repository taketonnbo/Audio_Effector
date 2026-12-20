using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using AudioEffector.Presentation.Services;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// アプリのテーマトークンに準拠した共通カスタムメッセージ・確認・エラーダイアログ
/// </summary>
public partial class CommonMessageDialog : Window
{
    private static readonly SolidColorBrush WarningAccentBrush = CreateFrozenBrush(0xD6, 0x9E, 0x2E);
    private static readonly SolidColorBrush ErrorAccentBrush = CreateFrozenBrush(0xE5, 0x3E, 0x3E);

    private readonly DialogButtons _buttons;
    private readonly bool _preferNegativeDefault;
    private DialogResultType _positiveResult;
    private DialogResultType _negativeResult;

    /// <summary>
    /// ユーザーが選択したダイアログ結果を取得します
    /// ウィンドウの閉じる操作等で明示的なボタン押下なしに閉じられた場合は安全側の既定結果を返します
    /// </summary>
    public DialogResultType Result { get; private set; }

    /// <summary>
    /// 表示対象のアイコン種別を取得します
    /// </summary>
    public DialogIcon DialogIcon { get; }

    /// <summary>
    /// 表示対象のボタン構成を取得します
    /// </summary>
    public DialogButtons DialogButtons => _buttons;

    /// <summary>
    /// 破壊的操作の確認ダイアログとして構成されているかどうかを取得します
    /// </summary>
    public bool IsDestructive { get; }

    /// <summary>
    /// 詳細情報テキストを取得します
    /// </summary>
    public string? Details { get; }

    /// <summary>
    /// 単体テスト用にクリップボード書き込み処理を差し替えるための内部フック（未設定時は <see cref="Clipboard.SetText(string)"/> を使用）
    /// </summary>
    internal Func<string, bool>? ClipboardWriter { get; set; }

    /// <summary>
    /// 指定されたメッセージ・タイトル・ボタン構成・アイコンで共通ダイアログを初期化します
    /// </summary>
    /// <param name="message">本文メッセージ</param>
    /// <param name="title">ダイアログタイトル</param>
    /// <param name="buttons">表示するボタン構成</param>
    /// <param name="icon">表示するアイコン種別</param>
    /// <param name="details">折りたたみ表示する詳細情報（未指定時は非表示）</param>
    /// <param name="isDestructive">破壊的操作の確認かどうか（<see langword="true"/> の場合は否定側ボタンを既定フォーカスとする）</param>
    public CommonMessageDialog(
        string message,
        string title,
        DialogButtons buttons = DialogButtons.Ok,
        DialogIcon icon = DialogIcon.Info,
        string? details = null,
        bool isDestructive = false)
    {
        InitializeComponent();
        WindowThemeHelper.EnableTitleBarTheme(this);

        _buttons = buttons;
        DialogIcon = icon;
        IsDestructive = isDestructive;
        Details = string.IsNullOrWhiteSpace(details) ? null : details;

        string normalizedTitle = string.IsNullOrWhiteSpace(title) ? "Audio Effector" : title;
        Title = normalizedTitle;
        HeaderTextBlock.Text = normalizedTitle;
        MessageTextBlock.Text = message ?? string.Empty;

        _preferNegativeDefault = isDestructive && buttons != DialogButtons.Ok;

        ApplyIconVisual(icon);
        ApplyButtonsLayout(buttons, _preferNegativeDefault);
        ApplyDetailsArea(Details);

        Loaded += CommonMessageDialog_Loaded;
    }

    private void CommonMessageDialog_Loaded(object sender, RoutedEventArgs e)
    {
        Button targetButton = _preferNegativeDefault && NegativeButton.Visibility == Visibility.Visible
            ? NegativeButton
            : PositiveButton;
        _ = targetButton.Focus();
        Keyboard.Focus(targetButton);
    }

    private void ApplyIconVisual(DialogIcon icon)
    {
        switch (icon)
        {
            case DialogIcon.Warning:
                IconGlyphTextBlock.Text = "!";
                AccentTopBar.Background = WarningAccentBrush;
                IconBadgeBorder.BorderBrush = WarningAccentBrush;
                IconGlyphTextBlock.Foreground = WarningAccentBrush;
                break;

            case DialogIcon.Error:
                IconGlyphTextBlock.Text = "×";
                AccentTopBar.Background = ErrorAccentBrush;
                IconBadgeBorder.BorderBrush = ErrorAccentBrush;
                IconGlyphTextBlock.Foreground = ErrorAccentBrush;
                break;

            case DialogIcon.Question:
                IconGlyphTextBlock.Text = "?";
                AccentTopBar.SetResourceReference(Border.BackgroundProperty, "NeonCyanBrush");
                IconBadgeBorder.SetResourceReference(Border.BorderBrushProperty, "NeonCyanBrush");
                IconGlyphTextBlock.SetResourceReference(TextBlock.ForegroundProperty, "NeonCyanBrush");
                break;

            case DialogIcon.Info:
            default:
                IconGlyphTextBlock.Text = "i";
                AccentTopBar.SetResourceReference(Border.BackgroundProperty, "NeonCyanBrush");
                IconBadgeBorder.SetResourceReference(Border.BorderBrushProperty, "NeonCyanBrush");
                IconGlyphTextBlock.SetResourceReference(TextBlock.ForegroundProperty, "NeonCyanBrush");
                break;
        }
    }

    private void ApplyButtonsLayout(DialogButtons buttons, bool preferNegativeDefault)
    {
        switch (buttons)
        {
            case DialogButtons.YesNo:
                _positiveResult = DialogResultType.Yes;
                _negativeResult = DialogResultType.No;
                Result = DialogResultType.No;
                PositiveButton.Content = "はい";
                NegativeButton.Content = "いいえ";
                NegativeButton.Visibility = Visibility.Visible;
                NegativeButton.IsCancel = true;
                PositiveButton.IsCancel = false;
                break;

            case DialogButtons.OkCancel:
                _positiveResult = DialogResultType.Ok;
                _negativeResult = DialogResultType.Cancel;
                Result = DialogResultType.Cancel;
                PositiveButton.Content = "OK";
                NegativeButton.Content = "キャンセル";
                NegativeButton.Visibility = Visibility.Visible;
                NegativeButton.IsCancel = true;
                PositiveButton.IsCancel = false;
                break;

            case DialogButtons.Ok:
            default:
                _positiveResult = DialogResultType.Ok;
                _negativeResult = DialogResultType.Ok;
                Result = DialogResultType.Ok;
                PositiveButton.Content = "OK";
                NegativeButton.Visibility = Visibility.Collapsed;
                NegativeButton.IsCancel = false;
                PositiveButton.IsCancel = true;
                break;
        }

        if (preferNegativeDefault)
        {
            PositiveButton.IsDefault = false;
            PositiveButton.SetResourceReference(StyleProperty, "DestructiveButtonStyle");

            NegativeButton.IsDefault = true;
            NegativeButton.SetResourceReference(StyleProperty, "PrimaryButtonStyle");
        }
        else
        {
            PositiveButton.IsDefault = true;
            PositiveButton.SetResourceReference(StyleProperty, "PrimaryButtonStyle");

            NegativeButton.IsDefault = false;
            NegativeButton.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
        }
    }

    private void ApplyDetailsArea(string? details)
    {
        if (string.IsNullOrWhiteSpace(details))
        {
            DetailsContainerBorder.Visibility = Visibility.Collapsed;
            DetailsTextBox.Text = string.Empty;
            return;
        }

        DetailsContainerBorder.Visibility = Visibility.Visible;
        DetailsExpander.IsExpanded = false;
        DetailsTextBox.Text = details;
        CopyFeedbackTextBlock.Visibility = Visibility.Collapsed;
    }

    private void PositiveButton_Click(object sender, RoutedEventArgs e)
    {
        Result = _positiveResult;
        TryCloseDialog(true);
    }

    private void NegativeButton_Click(object sender, RoutedEventArgs e)
    {
        Result = _negativeResult;
        TryCloseDialog(false);
    }

    private void CopyDetailsButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(Details))
        {
            return;
        }

        bool copied = TryCopyDetailsToClipboard(Details);
        CopyFeedbackTextBlock.Text = copied ? "クリップボードにコピーしました" : "コピーに失敗しました";
        CopyFeedbackTextBlock.Visibility = Visibility.Visible;
    }

    private bool TryCopyDetailsToClipboard(string text)
    {
        if (ClipboardWriter != null)
        {
            return ClipboardWriter(text);
        }

        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private void TryCloseDialog(bool dialogResult)
    {
        if (ComponentDispatcher.IsThreadModal)
        {
            DialogResult = dialogResult;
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
