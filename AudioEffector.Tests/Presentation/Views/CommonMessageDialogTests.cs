using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="CommonMessageDialog"/> のアイコン種別・ボタン構成・破壊的確認の既定ボタン・詳細折りたたみとコピー・
/// およびダーク／ライト両テーマ描画整合を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class CommonMessageDialogTests
{
    /// <summary>
    /// 各アイコン種別に対して期待されるアイコン記号が表示され、バインディングエラーが発生しないことを検証します。
    /// </summary>
    [Theory]
    [InlineData(DialogIcon.Info, "i")]
    [InlineData(DialogIcon.Question, "?")]
    [InlineData(DialogIcon.Warning, "!")]
    [InlineData(DialogIcon.Error, "×")]
    public void アイコン表示_アイコン種別指定時_対応する記号が表示されること(DialogIcon icon, string expectedGlyph)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var sut = new CommonMessageDialog("本文メッセージ", "タイトル", DialogButtons.Ok, icon);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);

            // Act
            rootContent.Measure(new Size(460, 400));
            rootContent.Arrange(new Rect(0, 0, 460, 400));
            rootContent.UpdateLayout();

            var glyphText = Assert.IsType<TextBlock>(sut.FindName("IconGlyphTextBlock"));
            var headerText = Assert.IsType<TextBlock>(sut.FindName("HeaderTextBlock"));
            var messageText = Assert.IsType<TextBlock>(sut.FindName("MessageTextBlock"));

            // Assert
            Assert.Equal(expectedGlyph, glyphText.Text);
            Assert.Equal("タイトル", headerText.Text);
            Assert.Equal("本文メッセージ", messageText.Text);
            Assert.Equal(icon, sut.DialogIcon);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// ボタン構成ごとに日本語ラベル・表示状態・IsDefault/IsCancel が正しく構成され、
    /// 各ボタン押下で期待される DialogResultType が設定されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(DialogButtons.Ok, "PositiveButton", "OK", Visibility.Collapsed, DialogResultType.Ok)]
    [InlineData(DialogButtons.YesNo, "PositiveButton", "はい", Visibility.Visible, DialogResultType.Yes)]
    [InlineData(DialogButtons.YesNo, "NegativeButton", "はい", Visibility.Visible, DialogResultType.No)]
    [InlineData(DialogButtons.OkCancel, "PositiveButton", "OK", Visibility.Visible, DialogResultType.Ok)]
    [InlineData(DialogButtons.OkCancel, "NegativeButton", "OK", Visibility.Visible, DialogResultType.Cancel)]
    public void ボタン操作_各ボタン構成で押下時_日本語ラベル表示と対応するResultが返ること(
        DialogButtons buttons,
        string clickButtonName,
        string expectedPositiveLabel,
        Visibility expectedNegativeVisibility,
        DialogResultType expectedResult)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var sut = new CommonMessageDialog("処理を実行しますか？", "確認", buttons, DialogIcon.Question);
            var positiveButton = Assert.IsType<Button>(sut.FindName("PositiveButton"));
            var negativeButton = Assert.IsType<Button>(sut.FindName("NegativeButton"));
            var targetButton = Assert.IsType<Button>(sut.FindName(clickButtonName));

            // Act
            targetButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert
            Assert.Equal(expectedPositiveLabel, positiveButton.Content);
            Assert.Equal(expectedNegativeVisibility, negativeButton.Visibility);
            Assert.True(positiveButton.IsDefault);
            Assert.False(negativeButton.IsDefault);
            Assert.Equal(buttons == DialogButtons.Ok, positiveButton.IsCancel);
            Assert.Equal(buttons != DialogButtons.Ok, negativeButton.IsCancel);
            Assert.Equal(expectedResult, sut.Result);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 破壊的操作の確認ダイアログでは否定ボタン（「いいえ」／「キャンセル」）が既定ボタンとなり、
    /// 明示的なボタン押下なしに閉じられた場合も安全側の結果が維持されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(DialogButtons.YesNo, "いいえ", DialogResultType.No)]
    [InlineData(DialogButtons.OkCancel, "キャンセル", DialogResultType.Cancel)]
    public void 破壊的確認_isDestructive有効時_否定側ボタンが既定ボタンとなり安全側既定結果が設定されること(
        DialogButtons buttons,
        string expectedNegativeLabel,
        DialogResultType expectedDefaultResult)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var sut = new CommonMessageDialog(
                "選択した項目を完全に削除します。元に戻せません。",
                "削除の確認",
                buttons,
                DialogIcon.Warning,
                details: null,
                isDestructive: true);

            var positiveButton = Assert.IsType<Button>(sut.FindName("PositiveButton"));
            var negativeButton = Assert.IsType<Button>(sut.FindName("NegativeButton"));

            // Act
            bool isPositiveDefault = positiveButton.IsDefault;
            bool isNegativeDefault = negativeButton.IsDefault;

            // Assert
            Assert.True(sut.IsDestructive);
            Assert.False(isPositiveDefault);
            Assert.True(isNegativeDefault);
            Assert.True(negativeButton.IsCancel);
            Assert.Equal(expectedNegativeLabel, negativeButton.Content);
            Assert.Equal(expectedDefaultResult, sut.Result);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// Details 未指定時は詳細エリアが非表示となり、Details 指定時のみ初期折りたたみ状態で表示され、
    /// コピーボタン押下で詳細テキストがクリップボードへ書き込まれることを検証します。
    /// </summary>
    [Fact]
    public void 詳細エリア_Details有無およびコピーボタン押下時_表示切替とクリップボードコピーが動作すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            const string stackTrace = "System.InvalidOperationException: テスト例外\r\n   at Sample.Run()";
            string? copiedText = null;

            var dialogWithoutDetails = new CommonMessageDialog("通常メッセージ", "通知", DialogButtons.Ok, DialogIcon.Info);
            var sut = new CommonMessageDialog("エラーが発生しました。", "エラー", DialogButtons.Ok, DialogIcon.Error, details: stackTrace);
            sut.ClipboardWriter = text =>
            {
                copiedText = text;
                return true;
            };

            var hiddenDetailsBorder = Assert.IsType<Border>(dialogWithoutDetails.FindName("DetailsContainerBorder"));
            var visibleDetailsBorder = Assert.IsType<Border>(sut.FindName("DetailsContainerBorder"));
            var detailsExpander = Assert.IsType<Expander>(sut.FindName("DetailsExpander"));
            var detailsTextBox = Assert.IsType<TextBox>(sut.FindName("DetailsTextBox"));
            var copyButton = Assert.IsType<Button>(sut.FindName("CopyDetailsButton"));
            var feedbackText = Assert.IsType<TextBlock>(sut.FindName("CopyFeedbackTextBlock"));

            // Act
            copyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert
            Assert.Equal(Visibility.Collapsed, hiddenDetailsBorder.Visibility);
            Assert.Equal(Visibility.Visible, visibleDetailsBorder.Visibility);
            Assert.False(detailsExpander.IsExpanded);
            Assert.Equal(stackTrace, detailsTextBox.Text);
            Assert.Equal(stackTrace, copiedText);
            Assert.Equal(Visibility.Visible, feedbackText.Visibility);
            Assert.Equal("クリップボードにコピーしました", feedbackText.Text);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// クリップボード書き込みが失敗した場合でも例外を送出せず失敗メッセージを表示することを検証します。
    /// </summary>
    [Fact]
    public void 詳細エリア_コピー処理が失敗した場合_例外を送出せず失敗フィードバックを表示すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = new CommonMessageDialog("エラーが発生しました。", "エラー", DialogButtons.Ok, DialogIcon.Error, details: "detail");
            sut.ClipboardWriter = _ => false;
            var copyButton = Assert.IsType<Button>(sut.FindName("CopyDetailsButton"));
            var feedbackText = Assert.IsType<TextBlock>(sut.FindName("CopyFeedbackTextBlock"));

            // Act
            copyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert
            Assert.Equal(Visibility.Visible, feedbackText.Visibility);
            Assert.Equal("コピーに失敗しました", feedbackText.Text);
        });
    }

    /// <summary>
    /// ダーク・ライト両テーマのリソース辞書適用状態でレイアウト計測してもバインディングエラーが発生せず、
    /// ウィンドウ背景およびプライマリボタンへテーマブラシが正しく適用されることを検証します。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void テーマ適用_ダークおよびライトテーマ描画時_バインディングエラー0件でテーマブラシが適用されること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            var commonStylesDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml");
            var sut = new CommonMessageDialog("テーマ連動確認", "通知", DialogButtons.OkCancel, DialogIcon.Info, details: "詳細ログ");
            sut.Resources.MergedDictionaries.Add(themeDict);
            sut.Resources.MergedDictionaries.Add(commonStylesDict);

            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);

            // Act
            rootContent.Measure(new Size(460, 500));
            rootContent.Arrange(new Rect(0, 0, 460, 500));
            rootContent.UpdateLayout();

            var positiveButton = Assert.IsType<Button>(sut.FindName("PositiveButton"));
            var negativeButton = Assert.IsType<Button>(sut.FindName("NegativeButton"));

            // Assert
            Assert.Same(themeDict["WindowBackgroundBrush"], sut.Background);
            Assert.Same(themeDict["NeonCyanBrush"], positiveButton.Background);
            Assert.Same(themeDict["InverseTextForegroundBrush"], positiveButton.Foreground);
            Assert.Same(themeDict["ControlBackgroundBrush"], negativeButton.Background);
            Assert.Same(themeDict["TextForegroundBrush"], negativeButton.Foreground);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 破壊的確認ダイアログ（isDestructive=true）において、CommonControlStyles.xaml の
    /// DestructiveButtonStyle / PrimaryButtonStyle が動的解決され、危険色ブラシおよび反転文字色が適用されることを検証します（Issue #750）。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void 共通ボタンスタイル動的解決_破壊的確認ダイアログ描画時_DestructiveとPrimaryが適用されること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            var commonStylesDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml");
            var sut = new CommonMessageDialog(
                "削除しますか？",
                "削除確認",
                DialogButtons.YesNo,
                DialogIcon.Warning,
                details: null,
                isDestructive: true);
            sut.Resources.MergedDictionaries.Add(themeDict);
            sut.Resources.MergedDictionaries.Add(commonStylesDict);

            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);

            // Act
            rootContent.Measure(new Size(460, 400));
            rootContent.Arrange(new Rect(0, 0, 460, 400));
            rootContent.UpdateLayout();

            var positiveButton = Assert.IsType<Button>(sut.FindName("PositiveButton"));
            var negativeButton = Assert.IsType<Button>(sut.FindName("NegativeButton"));

            // Assert
            Assert.Same(commonStylesDict["DestructiveButtonStyle"], positiveButton.Style);
            Assert.Same(commonStylesDict["PrimaryButtonStyle"], negativeButton.Style);
            Assert.Same(themeDict["DangerBrush"], positiveButton.Foreground);
            Assert.Same(themeDict["NeonCyanBrush"], negativeButton.Background);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }
}
