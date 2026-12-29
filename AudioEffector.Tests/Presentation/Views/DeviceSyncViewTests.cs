using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Ports;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="DeviceSyncView"/> の実 WPF 描画・詳細進捗パネル・ProgressBar OneWay バインディング・中止ボタン活性遷移を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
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

            var albums = new ObservableCollection<AlbumItemViewModel>();
            using var vm = new DeviceBrowserViewModel(
                albums,
                () => albums,
                () => { },
                dataTransferService: new DataTransferApplicationService(new Mock<IDeviceTransferGateway>().Object));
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

    /// <summary>
    /// 機器未選択・トラック未選択・転送可能の各状態遷移時、追加のユーザー入力なしで
    /// TransferSelectedButton.IsEnabled と TransferDisabledHintTextBlock が即時連動することを検証します。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void DeviceSyncView_転送事前条件の状態遷移時_転送ボタンIsEnabledとインラインヒントが即時連動すること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            using var converterResources = WpfStaTestHelper.EnsureAppConverterResources();

            string tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"AE_DeviceSyncView_{System.Guid.NewGuid():N}");
            System.IO.Directory.CreateDirectory(tempRoot);

            var track = new Track { Title = "Song", Artist = "Artist", Album = "Album", FilePath = System.IO.Path.Combine(tempRoot, "01.mp3") };
            var album = new AlbumItemViewModel(new Album("Album", "Artist", 2024, [track])) { IsSelected = false };
            var albums = new ObservableCollection<AlbumItemViewModel> { album };
            using var vm = new DeviceBrowserViewModel(
                albums,
                () => albums,
                () => { },
                getFileSizeBytes: _ => 1024L,
                readDeviceStorageSpace: (_, _) => (true, 1024L * 1024L, 1024L * 1024L * 10L),
                settingsService: null,
                dataTransferService: new DataTransferApplicationService(new Mock<IDeviceTransferGateway>().Object));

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

                var transferButton = Assert.IsType<Button>(sut.FindName("TransferSelectedButton"));
                var hintTextBlock = Assert.IsType<TextBlock>(sut.FindName("TransferDisabledHintTextBlock"));

                // Assert 1: 機器未選択時はボタン無効・ヒント表示
                Assert.False(transferButton.IsEnabled);
                Assert.Equal(Visibility.Visible, hintTextBlock.Visibility);
                Assert.Contains("接続機器を選択", hintTextBlock.Text);

                // Act 2: 機器選択（楽曲未選択）
                vm.SelectedDevice = new MainViewModel.DeviceViewModel
                {
                    Name = "Test Drive",
                    Type = MainViewModel.DeviceType.FileSystem,
                    RootPath = tempRoot
                };
                hostWindow.UpdateLayout();

                // Assert 2: 楽曲未選択時はボタン無効・ヒント更新
                Assert.False(transferButton.IsEnabled);
                Assert.Equal(Visibility.Visible, hintTextBlock.Visibility);
                Assert.Contains("アルバムまたは楽曲を選択", hintTextBlock.Text);

                // Act 3: 楽曲選択
                album.IsSelected = true;
                vm.UpdateSelectionSummary();
                hostWindow.UpdateLayout();

                // Assert 3: 転送可能状態ではボタン有効・ヒント非表示
                Assert.True(transferButton.IsEnabled);
                Assert.Equal(Visibility.Collapsed, hintTextBlock.Visibility);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow?.Close();
                if (System.IO.Directory.Exists(tempRoot))
                {
                    System.IO.Directory.Delete(tempRoot, recursive: true);
                }
            }
        });
    }
}
