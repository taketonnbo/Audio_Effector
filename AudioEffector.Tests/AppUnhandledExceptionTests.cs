using System;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests;

/// <summary>
/// <see cref="App.BuildUnhandledExceptionDialogContent"/> および未処理例外ダイアログの表示内容を検証するテストクラス。
/// </summary>
public sealed class AppUnhandledExceptionTests
{
    /// <summary>
    /// 未処理例外から日本語タイトル・メッセージおよびスタックトレース詳細が構築され、
    /// CommonMessageDialog で詳細エリアが折りたたまれた状態でコピー可能であることを検証します。
    /// </summary>
    [Fact]
    public void BuildUnhandledExceptionDialogContent_未処理例外発生時_日本語文言と折りたたみ詳細およびコピー機能が構成されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            Exception capturedException;
            try
            {
                throw new InvalidOperationException("テスト用の未処理例外");
            }
            catch (InvalidOperationException ex)
            {
                capturedException = ex;
            }

            // Act
            var (message, title, details) = App.BuildUnhandledExceptionDialogContent(capturedException);
            var themeDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/DarkTheme.xaml");
            var sut = new CommonMessageDialog(message, title, DialogButtons.Ok, DialogIcon.Error, details)
            {
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Opacity = 0
            };
            sut.Resources.MergedDictionaries.Add(themeDict);

            string? copiedText = null;
            sut.ClipboardWriter = text =>
            {
                copiedText = text;
                return true;
            };

            try
            {
                sut.Show();
                sut.UpdateLayout();

                var detailsExpander = Assert.IsType<Expander>(sut.FindName("DetailsExpander"));
                var detailsTextBox = Assert.IsType<TextBox>(sut.FindName("DetailsTextBox"));
                var copyButton = Assert.IsType<Button>(sut.FindName("CopyDetailsButton"));

                copyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                // Assert
                Assert.Equal("予期しないエラー", title);
                Assert.Contains("予期しないエラーが発生しました。", message);
                Assert.Contains("テスト用の未処理例外", message);
                Assert.Contains(nameof(InvalidOperationException), details);
                Assert.False(detailsExpander.IsExpanded);
                Assert.Equal(details, detailsTextBox.Text);
                Assert.Equal(details, copiedText);
            }
            finally
            {
                sut.Close();
            }
        });
    }
}
