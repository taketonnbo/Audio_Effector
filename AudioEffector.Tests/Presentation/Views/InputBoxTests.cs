using System;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="InputBox"/> のタイトル・プロンプト・初期値反映、インラインバリデーションによる
/// <see cref="InputBox.ValidationError"/> および <see cref="InputBox.CanConfirm"/> 制御、
/// 既存 2 引数コンストラクタ互換性、ダーク／ライト両テーマ描画整合を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class InputBoxTests
{
    /// <summary>
    /// 拡張コンストラクタで指定したタイトル・プロンプト・初期値が UI 要素へ正しく反映され、
    /// 日本語ボタン（「OK」「キャンセル」）と既定／キャンセルキー設定が構成されることを検証します。
    /// </summary>
    [Fact]
    public void 初期化_拡張コンストラクタ指定時_タイトルとプロンプトと初期値および日本語ボタンが反映されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var sut = new InputBox(
                message: "プレイリスト名を入力してください:",
                defaultText: "お気に入りドライブ",
                title: "新規プレイリスト",
                maxLength: 50,
                validator: null);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);

            // Act
            rootContent.Measure(new Size(440, 300));
            rootContent.Arrange(new Rect(0, 0, 440, 300));
            rootContent.UpdateLayout();

            var headerText = Assert.IsType<TextBlock>(sut.FindName("HeaderTextBlock"));
            var messageText = Assert.IsType<TextBlock>(sut.FindName("MessageTextBlock"));
            var inputTextBox = Assert.IsType<TextBox>(sut.FindName("InputTextBox"));
            var errorText = Assert.IsType<TextBlock>(sut.FindName("ValidationErrorTextBlock"));
            var okButton = Assert.IsType<Button>(sut.FindName("OkButton"));
            var cancelButton = Assert.IsType<Button>(sut.FindName("CancelButton"));

            // Assert
            Assert.Equal("新規プレイリスト", sut.Title);
            Assert.Equal("新規プレイリスト", sut.DialogTitle);
            Assert.Equal("新規プレイリスト", headerText.Text);
            Assert.Equal("プレイリスト名を入力してください:", messageText.Text);
            Assert.Equal("お気に入りドライブ", inputTextBox.Text);
            Assert.Equal("OK", okButton.Content);
            Assert.Equal("キャンセル", cancelButton.Content);
            Assert.True(okButton.IsDefault);
            Assert.True(cancelButton.IsCancel);
            Assert.True(sut.CanConfirm);
            Assert.True(okButton.IsEnabled);
            Assert.False(sut.HasValidationError);
            Assert.Equal(string.Empty, sut.ValidationError);
            Assert.Equal(Visibility.Collapsed, errorText.Visibility);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 既存の 2 引数コンストラクタでも既定タイトル「入力」と既定上限文字数が適用され、
    /// 後方互換性を維持して生成できることを検証します。
    /// </summary>
    [Fact]
    public void 互換性_既存2引数コンストラクタ呼び出し時_既定タイトルと初期値が設定されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();

            // Act
            var sut = new InputBox("名前を入力してください:", "初期値");

            // Assert
            Assert.Equal(InputBox.DefaultTitle, sut.Title);
            Assert.Equal(InputBox.DefaultTitle, sut.DialogTitle);
            Assert.Equal(InputBox.DefaultMaxLength, sut.MaxLength);
            Assert.Equal("名前を入力してください:", sut.Message);
            Assert.Equal("初期値", sut.InputText);
            Assert.True(sut.CanConfirm);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 空文字・空白のみ・文字数上限超過・カスタム重複バリデーションエラーの各入力で
    /// ValidationError が表示され CanConfirm および OK ボタンが無効化され、有効入力で復帰することを検証します。
    /// </summary>
    [Fact]
    public void インラインバリデーション_空文字空白上限超過およびカスタムエラー時_エラー表示とOK無効化が切り替わること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var sut = new InputBox(
                message: "プレイリスト名を入力してください:",
                defaultText: string.Empty,
                title: "新規プレイリスト",
                maxLength: 5,
                validator: value => string.Equals(value.Trim(), "重複", StringComparison.OrdinalIgnoreCase)
                    ? "同じ名前のプレイリストが既に存在します。"
                    : null);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            var errorText = Assert.IsType<TextBlock>(sut.FindName("ValidationErrorTextBlock"));
            var okButton = Assert.IsType<Button>(sut.FindName("OkButton"));

            // Act & Assert 1: 初期空文字
            rootContent.Measure(new Size(440, 300));
            rootContent.Arrange(new Rect(0, 0, 440, 300));
            rootContent.UpdateLayout();
            Assert.False(sut.CanConfirm);
            Assert.False(okButton.IsEnabled);
            Assert.True(sut.HasValidationError);
            Assert.NotEmpty(sut.ValidationError);
            Assert.Equal(Visibility.Visible, errorText.Visibility);

            // Act & Assert 2: 空白のみ
            sut.InputText = "   ";
            rootContent.UpdateLayout();
            Assert.False(sut.CanConfirm);
            Assert.False(okButton.IsEnabled);
            Assert.NotEmpty(sut.ValidationError);

            // Act & Assert 3: 文字数上限超過（maxLength=5 に対し 6 文字）
            sut.InputText = "123456";
            rootContent.UpdateLayout();
            Assert.False(sut.CanConfirm);
            Assert.False(okButton.IsEnabled);
            Assert.Contains("5 文字以内", sut.ValidationError);

            // Act & Assert 4: カスタム重複バリデーションエラー
            sut.InputText = "重複";
            rootContent.UpdateLayout();
            Assert.False(sut.CanConfirm);
            Assert.False(okButton.IsEnabled);
            Assert.Equal("同じ名前のプレイリストが既に存在します。", sut.ValidationError);
            Assert.Equal(Visibility.Visible, errorText.Visibility);

            // Act & Assert 5: 有効入力へ復帰
            sut.InputText = "正常名";
            rootContent.UpdateLayout();
            Assert.True(sut.CanConfirm);
            Assert.True(okButton.IsEnabled);
            Assert.False(sut.HasValidationError);
            Assert.Equal(string.Empty, sut.ValidationError);
            Assert.Equal(Visibility.Collapsed, errorText.Visibility);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// ダーク・ライト両テーマのリソース辞書適用状態でレイアウト計測してもバインディングエラーが発生せず、
    /// ウィンドウ背景およびアクションボタンへテーマブラシが正しく適用されることを検証します。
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
            var sut = new InputBox("プリセット名を入力してください:", "User Preset", "プリセットの保存");
            sut.Resources.MergedDictionaries.Add(themeDict);
            sut.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml"));

            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);

            // Act
            rootContent.Measure(new Size(440, 300));
            rootContent.Arrange(new Rect(0, 0, 440, 300));
            rootContent.UpdateLayout();

            var okButton = Assert.IsType<Button>(sut.FindName("OkButton"));
            var cancelButton = Assert.IsType<Button>(sut.FindName("CancelButton"));

            // Assert
            Assert.Same(themeDict["WindowBackgroundBrush"], sut.Background);
            Assert.Same(themeDict["NeonCyanBrush"], okButton.Background);
            Assert.Same(themeDict["InverseTextForegroundBrush"], okButton.Foreground);
            Assert.Same(themeDict["ControlBackgroundBrush"], cancelButton.Background);
            Assert.Same(themeDict["TextForegroundBrush"], cancelButton.Foreground);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// ダーク・ライト両テーマで StandardTextBoxStyle が適用された InputTextBox において、
    /// 通常時は ControlBackgroundBrush / BorderBrush、バリデーションエラー時は DangerBrush 枠線へ切り替わることを検証します（Issue #751）。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void テーマ適用_StandardTextBoxStyleおよびバリデーションエラー時_通常枠線とDangerBrushが両テーマで正しく切り替わること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            var sut = new InputBox("名前を入力してください:", "有効な入力", "入力確認");
            sut.Resources.MergedDictionaries.Add(themeDict);
            sut.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml"));

            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            var inputTextBox = Assert.IsType<TextBox>(sut.FindName("InputTextBox"));

            // Act 1: 有効入力状態
            rootContent.Measure(new Size(440, 300));
            rootContent.Arrange(new Rect(0, 0, 440, 300));
            rootContent.UpdateLayout();

            // Assert 1
            Assert.Same(themeDict["ControlBackgroundBrush"], inputTextBox.Background);
            Assert.Same(themeDict["TextForegroundBrush"], inputTextBox.Foreground);
            Assert.Same(themeDict["BorderBrush"], inputTextBox.BorderBrush);

            // Act 2: 空文字にしてバリデーションエラーを発生させる
            sut.InputText = string.Empty;
            rootContent.UpdateLayout();

            // Assert 2: エラー時は DangerBrush 枠線へ切り替わる
            Assert.True(sut.HasValidationError);
            Assert.Same(themeDict["DangerBrush"], inputTextBox.BorderBrush);

            // Act 3: 有効入力へ復帰させる
            sut.InputText = "復帰入力";
            rootContent.UpdateLayout();

            // Assert 3: 通常枠線へ戻る
            Assert.False(sut.HasValidationError);
            Assert.Same(themeDict["BorderBrush"], inputTextBox.BorderBrush);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }
}
