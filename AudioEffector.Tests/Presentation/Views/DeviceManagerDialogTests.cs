using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Ports;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="DeviceManagerDialog"/> のダーク／ライト両テーマでの描画整合、逆転送進捗パネル可視性、ProgressBar OneWay バインディング、および中止ボタン活性遷移を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
[Collection(AppServiceProviderTestGroup.Name)]
public sealed class DeviceManagerDialogTests
{
    /// <summary>
    /// DeviceManagerDialog をダーク／ライト両テーマで描画し、IsImporting 遷移時にバインディングエラー 0 件で
    /// 逆転送進捗パネル・ProgressBar・中止ボタン活性が連動することを検証します
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void DeviceManagerDialog_逆転送状態遷移時_バインディングエラー0件で進捗パネルと中止ボタンが連動すること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);

            var device = new MainViewModel.DeviceViewModel
            {
                Name = "Test USB",
                Type = MainViewModel.DeviceType.FileSystem,
                RootPath = string.Empty
            };

            using var vm = new DeviceManagerViewModel(
                device,
                string.Empty,
                new List<Album>(),
                dataTransferService: new DataTransferApplicationService(new Mock<IDeviceTransferGateway>().Object));
            WpfStaTestHelper.WaitForTaskWithDispatcherPump(
                vm.InitialLoadTask,
                TimeSpan.FromSeconds(5),
                "DeviceManagerViewModel.InitialLoadTask がタイムアウト内に完了しませんでした。");

            var sut = new DeviceManagerDialog(vm)
            {
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Opacity = 0
            };
            sut.Resources.MergedDictionaries.Add(themeDict);

            try
            {
                sut.Show();
                sut.UpdateLayout();

                var importPanel = Assert.IsType<Border>(sut.FindName("ImportProgressPanel"));
                var progressBar = Assert.IsType<ProgressBar>(sut.FindName("ImportProgressBar"));
                var cancelButton = Assert.IsType<Button>(sut.FindName("CancelImportButton"));
                var albumsControl = Assert.IsType<ItemsControl>(sut.FindName("DeviceAlbumsItemsControl"));

                // Assert 0: アルバム一覧に UI 仮想化が適用されていること
                Assert.True(VirtualizingPanel.GetIsVirtualizing(albumsControl));
                Assert.Equal(VirtualizationMode.Recycling, VirtualizingPanel.GetVirtualizationMode(albumsControl));

                // Assert 1: 初期状態（非逆転送）は進捗パネル非表示・中止ボタン非活性
                Assert.Equal(Visibility.Collapsed, importPanel.Visibility);
                Assert.False(cancelButton.IsEnabled);

                // Act 1: 逆転送中へ遷移
                vm.IsImporting = true;
                vm.ImportProgress = 64.0;
                sut.UpdateLayout();

                // Assert 2: 逆転送中は進捗パネル表示・ProgressBar 反映・中止ボタン活性・初期文言
                Assert.Equal(Visibility.Visible, importPanel.Visibility);
                Assert.Equal(64.0, progressBar.Value);
                Assert.True(cancelButton.IsEnabled);
                Assert.Equal("✕ 取り込みを中止", cancelButton.Content);

                // Act 2: キャンセル中へ遷移
                vm.IsCancellingImport = true;
                sut.UpdateLayout();

                // Assert 3: キャンセル中は中止ボタン非活性かつ文言が「中止中...」へ変化
                Assert.False(cancelButton.IsEnabled);
                Assert.Equal("中止中...", cancelButton.Content);

                // Act 3: 逆転送終了（非逆転送状態へ復帰）
                vm.IsCancellingImport = false;
                vm.IsImporting = false;
                sut.UpdateLayout();

                // Assert 4: 終了後は進捗パネル再格納・中止ボタン非活性
                Assert.Equal(Visibility.Collapsed, importPanel.Visibility);
                Assert.False(cancelButton.IsEnabled);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                vm.IsCancellingImport = false;
                vm.IsImporting = false;
                sut.Close();
            }
        });
    }

    /// <summary>
    /// 逆転送実行中にダイアログを閉じようとした際、IDialogService 経由の確認で「いいえ」を選択すると
    /// クローズがキャンセルされダイアログが開いたまま維持されることを検証します。
    /// </summary>
    [Fact]
    public void OnClosing_逆転送中にIDialogServiceでいいえ選択時_ダイアログクローズがキャンセルされること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var themeDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/DarkTheme.xaml");
            var device = new MainViewModel.DeviceViewModel
            {
                Name = "Test USB",
                Type = MainViewModel.DeviceType.FileSystem,
                RootPath = string.Empty
            };
            var dialogService = new FakeDialogService { ConfirmationResult = false };

            using var vm = new DeviceManagerViewModel(
                device,
                string.Empty,
                new List<Album>(),
                dialogService: dialogService,
                dataTransferService: new DataTransferApplicationService(new Mock<IDeviceTransferGateway>().Object));
            WpfStaTestHelper.WaitForTaskWithDispatcherPump(
                vm.InitialLoadTask,
                TimeSpan.FromSeconds(5),
                "DeviceManagerViewModel.InitialLoadTask がタイムアウト内に完了しませんでした。");

            var sut = new DeviceManagerDialog(vm, dialogService)
            {
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Opacity = 0
            };
            sut.Resources.MergedDictionaries.Add(themeDict);

            try
            {
                sut.Show();
                vm.IsImporting = true;

                // Act
                sut.Close();

                // Assert
                Assert.True(sut.IsVisible);
                var call = Assert.Single(dialogService.Calls);
                Assert.Equal(nameof(IDialogService.ShowConfirmation), call.MethodName);
                Assert.Equal("取り込み中止の確認", call.Title);
                Assert.True(call.IsDestructive);
                Assert.Equal(DialogIcon.Warning, call.Icon);
            }
            finally
            {
                vm.IsImporting = false;
                sut.Close();
            }
        });
    }
}
