using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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

    /// <summary>
    /// ダーク／ライト両テーマで EqualizerView を通常幅・狭幅で描画した際、10バンド領域の横スクロール設定・最小幅・
    /// 周波数ラベル非重複・右端スクロール可能性・および横スクロールバー表示時の 0 dB ガイド線／目盛り整列が維持されることを検証します。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void EqualizerView_通常幅と狭幅切替時_横スクロールとラベル非重複および0dBガイド線整列が維持されること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            var scrollBarDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/ScrollBarResources.xaml");
            using var converterResources = WpfStaTestHelper.EnsureAppConverterResources();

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
            vm.SelectedTab = "Sliders";
            vm.Bands[0].Gain = 4.5f;

            Window? hostWindow = null;
            try
            {
                var sut = new EqualizerView { DataContext = vm };
                sut.Resources.MergedDictionaries.Add(themeDict);
                sut.Resources.MergedDictionaries.Add(scrollBarDict);

                hostWindow = new Window
                {
                    Width = 950,
                    Height = 700,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Opacity = 0,
                    Content = sut
                };

                hostWindow.Show();
                hostWindow.UpdateLayout();

                var slidersContainer = Assert.IsType<Grid>(sut.FindName("SlidersTabContainer"));
                var scaleLabels = Assert.IsType<Grid>(sut.FindName("BandScaleLabels"));
                var zeroGuideLine = Assert.IsType<Border>(sut.FindName("ZeroDbGuideLine"));
                var scrollViewer = Assert.IsType<ScrollViewer>(sut.FindName("BandSlidersScrollViewer"));
                var itemsControl = Assert.IsType<ItemsControl>(sut.FindName("BandSlidersItemsControl"));

                // Assert 1: ScrollViewer と最小幅設定・通常幅での非スクロール状態
                Assert.Equal(ScrollBarVisibility.Auto, scrollViewer.HorizontalScrollBarVisibility);
                Assert.Equal(ScrollBarVisibility.Disabled, scrollViewer.VerticalScrollBarVisibility);
                Assert.Equal(480.0, itemsControl.MinWidth);
                Assert.Equal(Visibility.Collapsed, scrollViewer.ComputedHorizontalScrollBarVisibility);

                var expectedLabels = new[] { "31.25", "62.5", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" };
                AssertBandLabelsAndAlignment(slidersContainer, scaleLabels, zeroGuideLine, itemsControl, expectedLabels, requireMinBandWidth: false);

                // Act 2: 幅 1000px + 左サイドバー固定 (200px) + 右側情報パネル展開 (400px) 相当の狭幅へリサイズ
                hostWindow.Width = 400;
                hostWindow.UpdateLayout();

                // Assert 2: 横スクロールバー表示・最小幅保持・ラベル非重複・0 dB ガイド線／目盛り整列維持
                Assert.Equal(Visibility.Visible, scrollViewer.ComputedHorizontalScrollBarVisibility);
                Assert.True(scrollViewer.ExtentWidth >= 480.0, $"ExtentWidth ({scrollViewer.ExtentWidth}) が 480px 未満です。");
                Assert.True(scrollViewer.ScrollableWidth > 0.0, $"ScrollableWidth ({scrollViewer.ScrollableWidth}) が正の値ではありません。");
                AssertBandLabelsAndAlignment(slidersContainer, scaleLabels, zeroGuideLine, itemsControl, expectedLabels, requireMinBandWidth: true);

                // Act 3: 横スクロールを右端まで移動して 16k バンドの到達と縦位置整合を確認
                scrollViewer.ScrollToRightEnd();
                hostWindow.UpdateLayout();

                Assert.True(scrollViewer.HorizontalOffset > 0.0, "横スクロールが右端へ移動していません。");
                var lastContainer = Assert.IsType<ContentPresenter>(itemsControl.ItemContainerGenerator.ContainerFromIndex(expectedLabels.Length - 1));
                var lastSlider = Assert.IsType<Slider>(FindVisualDescendants<Slider>(lastContainer).Single());
                var lastBounds = lastContainer.TransformToAncestor(scrollViewer).TransformBounds(new Rect(new Point(0, 0), new Size(lastContainer.ActualWidth, lastContainer.ActualHeight)));
                Assert.True(lastBounds.Right <= scrollViewer.ViewportWidth + 1.0, $"右端バンドがビューポート内に収まっていません: Right={lastBounds.Right}, ViewportWidth={scrollViewer.ViewportWidth}");
                AssertVerticalCenterAligned(slidersContainer, zeroGuideLine, lastSlider, "横スクロール右端時の 16k スライダー");

                // Assert 4: BandViewModel リセットコマンドが正常動作すること（ダブルクリックリセットの実行先）
                Assert.True(vm.Bands[0].ResetGainCommand.CanExecute(null));
                vm.Bands[0].ResetGainCommand.Execute(null);
                Assert.Equal(0.0f, vm.Bands[0].Gain);

                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow?.Close();
            }
        });
    }

    private static void AssertBandLabelsAndAlignment(
        FrameworkElement slidersContainer,
        FrameworkElement scaleLabels,
        FrameworkElement zeroGuideLine,
        ItemsControl itemsControl,
        string[] expectedLabels,
        bool requireMinBandWidth)
    {
        Assert.Equal(expectedLabels.Length, itemsControl.Items.Count);

        var labelRects = new List<Rect>(expectedLabels.Length);
        var actualLabels = new List<string>(expectedLabels.Length);

        for (int i = 0; i < expectedLabels.Length; i++)
        {
            var container = Assert.IsType<ContentPresenter>(itemsControl.ItemContainerGenerator.ContainerFromIndex(i));
            if (requireMinBandWidth)
            {
                Assert.True(container.ActualWidth >= 44.0, $"バンド {i} ({expectedLabels[i]}) の幅が不足しています: {container.ActualWidth:F1}px");
            }

            var labelTextBlock = FindVisualDescendants<TextBlock>(container)
                .First(tb => Grid.GetRow(tb) == 0);
            actualLabels.Add(labelTextBlock.Text);

            var rect = labelTextBlock.TransformToAncestor(itemsControl)
                .TransformBounds(new Rect(new Point(0, 0), new Size(labelTextBlock.ActualWidth, labelTextBlock.ActualHeight)));
            labelRects.Add(rect);

            var slider = Assert.IsType<Slider>(FindVisualDescendants<Slider>(container).Single());
            Assert.True(slider.IsHitTestVisible, $"バンド {i} のスライダーが操作不能です。");
            AssertVerticalCenterAligned(slidersContainer, zeroGuideLine, slider, $"バンド {i} ({expectedLabels[i]}) のスライダー");
        }

        Assert.Equal(expectedLabels, actualLabels);

        for (int i = 1; i < labelRects.Count; i++)
        {
            Assert.True(
                labelRects[i - 1].Right < labelRects[i].Left,
                $"周波数ラベルが重複しています: '{actualLabels[i - 1]}' Right={labelRects[i - 1].Right:F1}, '{actualLabels[i]}' Left={labelRects[i].Left:F1}");
        }

        AssertVerticalCenterAligned(slidersContainer, zeroGuideLine, scaleLabels, "左端 dB スケール目盛り");
    }

    private static void AssertVerticalCenterAligned(
        FrameworkElement ancestor,
        FrameworkElement expectedElement,
        FrameworkElement actualElement,
        string label)
    {
        double expectedCenterY = expectedElement.TransformToAncestor(ancestor)
            .Transform(new Point(0, expectedElement.ActualHeight / 2.0)).Y;
        double actualCenterY = actualElement.TransformToAncestor(ancestor)
            .Transform(new Point(0, actualElement.ActualHeight / 2.0)).Y;

        Assert.True(
            Math.Abs(expectedCenterY - actualCenterY) <= 0.5,
            $"{label} の垂直中心が 0 dB ガイド線とずれています: ZeroDbGuideLine={expectedCenterY:F2}, {label}={actualCenterY:F2}");
    }

    private static IEnumerable<T> FindVisualDescendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in FindVisualDescendants<T>(child))
            {
                yield return descendant;
            }
        }
    }

    /// <summary>
    /// EqualizerView のバイパス・A/B比較・自動切替・プリアンプ・ピークメーター・タブ・音量・プリセット操作の各コントロールに
    /// 期待する AutomationProperties.Name および UIA Peer 名が露出することを検証します。
    /// </summary>
    [Fact]
    public void EqualizerView_主要操作コントロール_AutomationPropertiesNameとUIA名が露出すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var themeDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/DarkTheme.xaml");
            var commonStylesDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml");
            using var converterResources = WpfStaTestHelper.EnsureAppConverterResources();

            var audioEngineMock = new Mock<IAudioEngine>();
            var settingsRepoMock = new Mock<ISettingsRepository>();
            settingsRepoMock.Setup(r => r.GetValueAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string?)null);
            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(AppSettings.Default.WithPlayback(p => p.WithVolume(0.5f)));
            var legacyAudioMock = new Mock<IAudioService>();
            var eventBus = new InMemoryEventBus();
            var trackRepoMock = new Mock<ITrackRepository>();

            var eqAppService = new EqualizerApplicationService(audioEngineMock.Object, settingsRepoMock.Object, eventBus, legacyAudioMock.Object);
            var audioAppService = new AudioApplicationService(audioEngineMock.Object, trackRepoMock.Object, eventBus, playbackOrderStrategy: null, legacyAudioService: legacyAudioMock.Object);
            using var vm = new EqualizerViewModel(eqAppService, audioAppService, eventBus, settingsMock.Object, legacyAudioMock.Object);

            Window? hostWindow = null;
            try
            {
                var sut = new EqualizerView { DataContext = vm };
                sut.Resources.MergedDictionaries.Add(themeDict);
                sut.Resources.MergedDictionaries.Add(commonStylesDict);

                hostWindow = new Window
                {
                    Width = 950,
                    Height = 700,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Opacity = 0,
                    Content = sut
                };

                // Act
                hostWindow.Show();
                hostWindow.UpdateLayout();

                var allControls = FindVisualDescendants<FrameworkElement>(sut).ToList();

                // Assert: ボタン・トグルボタン・チェックボックス・スライダー・プログレスバー・コンボボックスの UIA 名
                var expectedButtonNames = new[]
                {
                    "比較スロット A へ切り替え",
                    "比較スロット B へ切り替え",
                    "スロット A の設定をスロット B へコピー",
                    "スロット B の設定をスロット A へコピー",
                    "自動切替ルール設定",
                    "スライダー",
                    "カーブ",
                    "音量を上げる",
                    "音量を下げる",
                    "プリセットを保存",
                    "新規プリセットとして保存",
                    "プリセット名を変更",
                    "プリセットをリセット",
                    "プリセットを削除",
                    "プリセットを取り込む",
                    "プリセットを書き出す",
                    "AutoEQ プロファイルを取り込む"
                };

                foreach (string expectedName in expectedButtonNames)
                {
                    var button = Assert.Single(allControls.OfType<Button>(), b => string.Equals(AutomationProperties.GetName(b), expectedName, StringComparison.Ordinal));
                    Assert.Equal(expectedName, new ButtonAutomationPeer(button).GetName());
                }

                var bypassToggle = Assert.Single(allControls.OfType<ToggleButton>(), t => t is not CheckBox && string.Equals(AutomationProperties.GetName(t), "イコライザーの有効／バイパス", StringComparison.Ordinal));
                Assert.Equal("イコライザーの有効／バイパス", AutomationProperties.GetName(bypassToggle));
                Assert.Equal("イコライザーの有効／バイパス", new ToggleButtonAutomationPeer(bypassToggle).GetName());

                var expectedCheckBoxNames = new[] { "自動切替", "Auto Gain", "Limiter", "スペクトラム重ね合わせ" };
                foreach (string expectedName in expectedCheckBoxNames)
                {
                    var checkBox = Assert.Single(allControls.OfType<CheckBox>(), cb => string.Equals(AutomationProperties.GetName(cb), expectedName, StringComparison.Ordinal));
                    Assert.Equal(expectedName, new CheckBoxAutomationPeer(checkBox).GetName());
                }

                var preampSlider = Assert.Single(allControls.OfType<Slider>(), s => string.Equals(AutomationProperties.GetName(s), "プリアンプゲイン", StringComparison.Ordinal));
                Assert.Equal("プリアンプゲイン", new SliderAutomationPeer(preampSlider).GetName());

                var volumeSlider = Assert.Single(allControls.OfType<Slider>(), s => string.Equals(AutomationProperties.GetName(s), "音量", StringComparison.Ordinal));
                Assert.Equal("音量", new SliderAutomationPeer(volumeSlider).GetName());

                var peakProgressBar = Assert.Single(allControls.OfType<ProgressBar>());
                Assert.Equal("イコライザー出力ピークレベル", AutomationProperties.GetName(peakProgressBar));
                Assert.Equal("イコライザー出力ピークレベル", new ProgressBarAutomationPeer(peakProgressBar).GetName());

                var presetComboBox = Assert.Single(allControls.OfType<ComboBox>());
                Assert.Equal("プリセット選択", AutomationProperties.GetName(presetComboBox));
                Assert.Equal("プリセット選択", new ComboBoxAutomationPeer(presetComboBox).GetName());
            }
            finally
            {
                hostWindow?.Close();
            }
        });
    }
}
