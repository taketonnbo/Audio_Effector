using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="DeviceSyncView"/> の実 WPF 描画・詳細進捗パネル・ProgressBar OneWay バインディング・中止ボタン活性遷移を検証するテストクラス
/// </summary>
public sealed class DeviceSyncViewTests
{
    /// <summary>
    /// DeviceSyncView をダーク／ライト両テーマで実 WPF ホストウィンドウ上へ描画した際、
    /// バインディングエラー 0 件で詳細進捗パネルと中止ボタンの可視性・活性状態が IsTransferring に連動することを検証します
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void DeviceSyncView_転送状態遷移時_バインディングエラー0件で詳細進捗パネルと中止ボタンが連動すること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);

            var albums = new ObservableCollection<Album>();
            using var vm = new DeviceBrowserViewModel(albums, () => albums, () => { });
            using var converterResources = WpfStaTestHelper.EnsureAppConverterResources();

            Window? hostWindow = null;
            try
            {
                var sut = new DeviceSyncView { DataContext = vm };
                sut.Resources.MergedDictionaries.Add(themeDict);

                hostWindow = new Window
                {
                    Width = 800,
                    Height = 700,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Opacity = 0,
                    Content = sut
                };

                hostWindow.Show();
                hostWindow.UpdateLayout();

                var progressPanel = Assert.IsType<Border>(sut.FindName("TransferProgressPanel"));
                var progressBar = Assert.IsType<ProgressBar>(sut.FindName("TransferProgressBar"));
                var cancelButton = Assert.IsType<Button>(sut.FindName("CancelTransferButton"));

                // Assert 1: 初期状態（非転送）はパネル非表示・中止ボタン非活性
                Assert.Equal(Visibility.Collapsed, progressPanel.Visibility);
                Assert.False(cancelButton.IsEnabled);

                // Act: 転送中へ遷移
                vm.IsTransferring = true;
                vm.TransferProgress = 55.0;
                hostWindow.UpdateLayout();

                // Assert 2: 転送中はパネル表示・プログレスバー反映・中止ボタン活性
                Assert.Equal(Visibility.Visible, progressPanel.Visibility);
                Assert.Equal(55.0, progressBar.Value);
                Assert.True(cancelButton.IsEnabled);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow?.Close();
            }
        });
    }
}
