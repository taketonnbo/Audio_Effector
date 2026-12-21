using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="ShortcutListDialog"/> のダーク／ライト両テーマ描画整合・バインディングエラー 0 件・
/// 設定画面遷移ボタン・閉じるボタン構成を検証する結合テストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class ShortcutListDialogTests
{
    /// <summary>
    /// ダーク／ライト両テーマ適用下で計測・レイアウトしてもバインディングエラーが発生せず、
    /// カスタム／標準一覧とテーマブラシが正しく適用されることを検証します。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void テーマ適用_ダークおよびライトテーマ描画時_バインディングエラー0件で描画されること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            var settings = new UiSettings
            {
                PlayPauseShortcut = ShortcutKeyHelper.CreateConfig(Key.Space, ModifierKeys.Control),
            };
            var vm = new ShortcutListDialogViewModel(settings);

            var sut = new ShortcutListDialog(vm);
            sut.Resources.MergedDictionaries.Add(themeDict);
            sut.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml"));
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);

            // Act
            rootContent.Measure(new Size(620, 560));
            rootContent.Arrange(new Rect(0, 0, 620, 560));
            rootContent.UpdateLayout();

            var customList = Assert.IsType<ItemsControl>(sut.FindName("CustomShortcutsItemsControl"));
            var standardList = Assert.IsType<ItemsControl>(sut.FindName("StandardShortcutsItemsControl"));
            var openSettingsButton = Assert.IsType<Button>(sut.FindName("OpenSettingsButton"));
            var closeButton = Assert.IsType<Button>(sut.FindName("CloseButton"));

            // Assert
            Assert.Equal("キーボードショートカット一覧", sut.Title);
            Assert.Equal(WindowStartupLocation.CenterOwner, sut.WindowStartupLocation);
            Assert.Same(themeDict["WindowBackgroundBrush"], sut.Background);
            Assert.Same(themeDict["NeonCyanBrush"], closeButton.Background);
            Assert.Equal(7, customList.Items.Count);
            Assert.Equal(6, standardList.Items.Count);
            Assert.True(closeButton.IsDefault);
            Assert.True(closeButton.IsCancel);
            Assert.NotNull(openSettingsButton.Command);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 「ショートカット設定を開く...」ボタン押下時に OpenShortcutSettingsRequested が true になることを検証します。
    /// </summary>
    [Fact]
    public void 設定を開くボタン_クリック時_OpenShortcutSettingsRequestedがtrueになること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = new ShortcutListDialog(new ShortcutListDialogViewModel(new UiSettings()));
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(620, 560));
            rootContent.Arrange(new Rect(0, 0, 620, 560));
            rootContent.UpdateLayout();

            var openSettingsButton = Assert.IsType<Button>(sut.FindName("OpenSettingsButton"));
            Assert.NotNull(openSettingsButton.Command);

            // Act
            openSettingsButton.Command.Execute(openSettingsButton.CommandParameter);

            // Assert
            Assert.True(sut.OpenShortcutSettingsRequested);
        });
    }
}
