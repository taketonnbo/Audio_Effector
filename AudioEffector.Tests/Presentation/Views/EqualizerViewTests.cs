using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Infrastructure.Ipc;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="EqualizerView"/> のデフォルトプリセット削除ボタン無効化とツールチップ連動を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class EqualizerViewTests
{
    /// <summary>
    /// ダーク／ライト両テーマで EqualizerView を描画した際、デフォルトプリセット選択時は DELETE ボタンが無効化され
    /// 「デフォルトプリセットは削除できません」のツールチップが表示され、カスタムプリセット選択時に即時有効化されることを検証します。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void EqualizerView_デフォルトとカスタムプリセット切替時_削除ボタンIsEnabledとツールチップが即時連動すること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            using var converterResources = WpfStaTestHelper.EnsureAppConverterResources();

            var defaultPreset = EqualizerPreset.CreateFlat();
            var customPreset = EqualizerPreset.Create10Band("My Custom", [1, 0, 0, 0, 0, 0, 0, 0, 0, 1], isCustom: true);

            var audioEngineMock = new Mock<IAudioEngine>();
            audioEngineMock.Setup(e => e.SetEqualizerBandGainAsync(It.IsAny<int>(), It.IsAny<float>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetVolumeAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var settingsRepoMock = new Mock<ISettingsRepository>();
            settingsRepoMock.Setup(r => r.GetValueAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string?)null);

            var persistedSettings = AppSettings.Default.WithPlayback(p => p.WithVolume(0.5f));
            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => persistedSettings);
            settingsMock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
                .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => persistedSettings = update(persistedSettings))
                .Returns(Task.CompletedTask);

            var legacyAudioMock = new Mock<IAudioService>();
            var eventBus = new InMemoryEventBus();
            var trackRepoMock = new Mock<ITrackRepository>();

            var eqAppService = new EqualizerApplicationService(
                audioEngineMock.Object,
                settingsRepoMock.Object,
                eventBus,
                legacyAudioMock.Object);
            var audioAppService = new AudioApplicationService(
                audioEngineMock.Object,
                trackRepoMock.Object,
                eventBus,
                playbackOrderStrategy: null,
                legacyAudioService: legacyAudioMock.Object);

            using var vm = new EqualizerViewModel(eqAppService, audioAppService, eventBus, settingsMock.Object, legacyAudioMock.Object);
            vm.Presets.Clear();
            vm.Presets.Add(defaultPreset);
            vm.Presets.Add(customPreset);
            vm.SelectedPreset = defaultPreset;

            Window? hostWindow = null;
            try
            {
                var sut = new EqualizerView { DataContext = vm };
                sut.Resources.MergedDictionaries.Add(themeDict);

                hostWindow = new Window
                {
                    Width = 900,
                    Height = 700,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Opacity = 0,
                    Content = sut
                };

                hostWindow.Show();
                hostWindow.UpdateLayout();

                var deleteButton = Assert.IsType<Button>(sut.FindName("DeletePresetButton"));

                // Assert 1: デフォルトプリセット選択時は無効・理由ツールチップ表示
                Assert.False(deleteButton.IsEnabled);
                Assert.Equal("デフォルトプリセットは削除できません", deleteButton.ToolTip);

                // Act: カスタムプリセットへ切替
                vm.SelectedPreset = customPreset;
                hostWindow.UpdateLayout();

                // Assert 2: カスタムプリセット選択時は即時有効化
                Assert.True(deleteButton.IsEnabled);
                Assert.Contains("削除", deleteButton.ToolTip?.ToString());
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow?.Close();
            }
        });
    }
}
