using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="AutoEqImportDialog"/> のファイルサイズ超過・読込失敗・解析失敗時のインラインエラーバナー表示および自動クリアを検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class AutoEqImportDialogTests
{
    /// <summary>
    /// ダーク／ライト両テーマで AutoEqImportDialog を描画した際、ファイルサイズ超過・不在ファイル読込・解析失敗で
    /// モーダルを重ねずにインラインエラーバナーが表示され、再入力や正常ファイル読込時に自動クリアされることを検証します。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void AutoEqImportDialog_読込および解析エラー時_インラインエラーバナーが表示され再入力で自動クリアされること(string themePath)
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_AutoEqDialog_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        string oversizedFile = Path.Combine(tempRoot, "oversized.txt");
        string missingFile = Path.Combine(tempRoot, "missing.txt");
        string validFile = Path.Combine(tempRoot, "Sony_WH1000XM5.txt");

        try
        {
            using (var fs = new FileStream(oversizedFile, FileMode.Create, FileAccess.Write))
            {
                fs.SetLength((1 * 1024 * 1024) + 16);
            }

            File.WriteAllText(
                validFile,
                "Preamp: -2.0 dB\nGraphicEQ: 31 1.0; 62 0.5; 125 0.0; 250 0.0; 500 0.0; 1000 0.0; 2000 0.5; 4000 1.0; 8000 1.5; 16000 1.0");

            WpfStaTestHelper.RunInStaThread(() =>
            {
                // Arrange
                using var listener = new BindingErrorTraceListener();
                var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);

                AutoEqImportDialog? sut = null;
                try
                {
                    sut = new AutoEqImportDialog
                    {
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = -2000,
                        Top = -2000,
                        ShowInTaskbar = false,
                        Opacity = 0
                    };
                    sut.Resources.MergedDictionaries.Add(themeDict);
                    sut.Show();
                    sut.UpdateLayout();

                    var errorBanner = Assert.IsType<Border>(sut.FindName("ErrorBannerBorder"));
                    var errorText = Assert.IsType<TextBlock>(sut.FindName("ErrorBannerTextBlock"));
                    var profileBox = Assert.IsType<TextBox>(sut.FindName("ProfileTextBox"));
                    var importButton = Assert.IsType<Button>(sut.FindName("ImportApplyButton"));

                    // Assert 0: 初期状態はエラーなし
                    Assert.False(sut.HasError);
                    Assert.Equal(Visibility.Collapsed, errorBanner.Visibility);

                    // Act & Assert 1: 1MB 超過ファイル読込 -> インラインエラー表示
                    Assert.False(sut.TryLoadProfileFile(oversizedFile));
                    Assert.True(sut.HasError);
                    Assert.Contains("上限 1MB", sut.ErrorMessage);
                    Assert.Equal(Visibility.Visible, errorBanner.Visibility);
                    Assert.Contains("上限 1MB", errorText.Text);

                    // Act & Assert 2: テキスト再入力 -> エラー自動クリア
                    profileBox.Text = "invalid text";
                    Assert.False(sut.HasError);
                    Assert.Equal(Visibility.Collapsed, errorBanner.Visibility);
                    Assert.False(importButton.IsEnabled);

                    // Act & Assert 3: 解析失敗状態で適用検証 -> インラインエラー表示
                    Assert.False(sut.TryValidateForApply());
                    Assert.True(sut.HasError);
                    Assert.Equal(Visibility.Visible, errorBanner.Visibility);

                    // Act & Assert 4: 存在しないファイル読込 -> 読込失敗インラインエラー表示
                    Assert.False(sut.TryLoadProfileFile(missingFile));
                    Assert.True(sut.HasError);
                    Assert.Contains("読み込みに失敗", sut.ErrorMessage);
                    Assert.Equal(Visibility.Visible, errorBanner.Visibility);

                    // Act & Assert 5: 有効なファイル読込 -> エラークリア＆適用可能
                    Assert.True(sut.TryLoadProfileFile(validFile));
                    Assert.False(sut.HasError);
                    Assert.Equal(Visibility.Collapsed, errorBanner.Visibility);
                    Assert.True(importButton.IsEnabled);
                    Assert.Equal("Sony_WH1000XM5", sut.PresetName);
                    Assert.True(sut.TryValidateForApply());
                    Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
                }
                finally
                {
                    sut?.Close();
                }
            });
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
