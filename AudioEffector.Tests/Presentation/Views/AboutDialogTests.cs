using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="AboutDialog"/> のダーク／ライト両テーマ描画整合・バインディングエラー 0 件・
/// タブ切替・バージョン情報コピー・閉じるボタン構成を検証する結合テストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class AboutDialogTests
{
    /// <summary>
    /// ダーク／ライト両テーマ適用下で計測・レイアウトしてもバインディングエラーが発生せず、
    /// バージョン情報・ライセンス本文・テーマブラシが正しく適用されることを検証します。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void テーマ適用_ダークおよびライトテーマ描画時_バインディングエラー0件で描画されること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string tempDir = Path.Combine(Path.GetTempPath(), $"ae_about_view_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                File.WriteAllText(Path.Combine(tempDir, "LICENSE"), "MIT License Test", Encoding.UTF8);
                File.WriteAllText(Path.Combine(tempDir, "THIRD-PARTY-NOTICES.md"), "Notice Test", Encoding.UTF8);

                using var listener = new BindingErrorTraceListener();
                var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
                var vm = new AboutDialogViewModel(tempDir, typeof(AboutDialog).Assembly, toastService: null, clipboardWriter: _ => true);

                var sut = new AboutDialog(vm);
                sut.Resources.MergedDictionaries.Add(themeDict);
                sut.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml"));
                var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);

                // Act
                rootContent.Measure(new Size(660, 560));
                rootContent.Arrange(new Rect(0, 0, 660, 560));
                rootContent.UpdateLayout();

                var licenseBox = Assert.IsType<TextBox>(sut.FindName("LicenseTextBox"));
                var noticesBox = Assert.IsType<TextBox>(sut.FindName("ThirdPartyNoticesTextBox"));
                var appIconImage = Assert.IsType<Image>(sut.FindName("AppIconImage"));
                var copyButton = Assert.IsType<Button>(sut.FindName("CopyVersionButton"));
                var closeButton = Assert.IsType<Button>(sut.FindName("CloseButton"));
                var feedbackText = Assert.IsType<TextBlock>(sut.FindName("ActionFeedbackTextBlock"));

                copyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

                // Assert
                Assert.Equal("Audio Effector について", sut.Title);
                Assert.Equal(WindowStartupLocation.CenterOwner, sut.WindowStartupLocation);
                Assert.Same(themeDict["WindowBackgroundBrush"], sut.Background);
                Assert.Same(themeDict["NeonCyanBrush"], closeButton.Background);
                var iconBitmap = Assert.IsAssignableFrom<BitmapSource>(appIconImage.Source);
                Assert.True(iconBitmap.PixelWidth >= 256, $"高解像度アイコンフレームが選択されていません: {iconBitmap.PixelWidth}x{iconBitmap.PixelHeight}");
                Assert.True(iconBitmap.IsFrozen);
                Assert.Equal("MIT License Test", licenseBox.Text);
                Assert.Equal("Notice Test", noticesBox.Text);
                Assert.True(licenseBox.IsReadOnly);
                Assert.True(noticesBox.IsReadOnly);
                Assert.True(closeButton.IsDefault);
                Assert.True(closeButton.IsCancel);
                Assert.Equal(Visibility.Visible, feedbackText.Visibility);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        });
    }
}
