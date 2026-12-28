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
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Ipc;
using AudioEffector.Presentation.Controls;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using DomainTrack = AudioEffector.Domain.Entities.Track;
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

                var bandSlidersItemsControl = Assert.IsType<ItemsControl>(sut.FindName("BandSlidersItemsControl"));
                var bandSliders = FindVisualDescendants<Slider>(bandSlidersItemsControl).ToList();
                var expectedBandNames = new[]
                {
                    "31.25Hz バンドゲイン",
                    "62.5Hz バンドゲイン",
                    "125Hz バンドゲイン",
                    "250Hz バンドゲイン",
                    "500Hz バンドゲイン",
                    "1kHz バンドゲイン",
                    "2kHz バンドゲイン",
                    "4kHz バンドゲイン",
                    "8kHz バンドゲイン",
                    "16kHz バンドゲイン"
                };

                Assert.Equal(expectedBandNames.Length, bandSliders.Count);
                Assert.Equal(expectedBandNames.Length, bandSliders.Select(AutomationProperties.GetName).Distinct(StringComparer.Ordinal).Count());
                for (int i = 0; i < expectedBandNames.Length; i++)
                {
                    Assert.Equal(expectedBandNames[i], AutomationProperties.GetName(bandSliders[i]));
                    Assert.Equal(expectedBandNames[i], new SliderAutomationPeer(bandSliders[i]).GetName());
                    Assert.DoesNotContain(nameof(BandViewModel), new SliderAutomationPeer(bandSliders[i]).GetName(), StringComparison.Ordinal);
                }
            }
            finally
            {
                hostWindow?.Close();
            }
        });
    }

    /// <summary>
    /// ダーク／ライト両テーマで EqualizerView を 1000×650＋スペクトラム展開相当（950×336）、
    /// スペクトラム収納相当（950×476）、および最大化相当（1600×860）で配置した際、
    /// コンパクト高でも縦スクロール無しで主要コントロールが見切れず収まり、
    /// 0 dB ガイド線・目盛り・10バンドスライダーが整列し、通常／最大化時にスライダーが自然に伸長・上限維持され、
    /// カーブタブも含め BindingError が 0 件であることを検証します。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void EqualizerView_コンパクト高と通常高および最大化相当_見切れゼロと目盛り整列およびスライダー伸縮が成立すること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            var commonStylesDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml");
            var scrollBarDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/ScrollBarResources.xaml");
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
            vm.SelectedTab = "Sliders";

            Window? hostWindow = null;
            try
            {
                var sut = new EqualizerView { DataContext = vm };
                sut.Resources.MergedDictionaries.Add(themeDict);
                sut.Resources.MergedDictionaries.Add(commonStylesDict);
                sut.Resources.MergedDictionaries.Add(scrollBarDict);

                hostWindow = new Window
                {
                    Width = 950,
                    Height = 336,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Opacity = 0,
                    Content = sut
                };

                // Act 1: 1000×650 + スペクトラム展開相当の制約高さ
                hostWindow.Show();
                hostWindow.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                var rootScrollViewer = Assert.IsType<ScrollViewer>(sut.FindName("RootScrollViewer"));
                var preampSlider = Assert.IsType<Slider>(sut.FindName("PreampSlider"));
                var peakMeter = Assert.IsType<ProgressBar>(sut.FindName("OutputPeakProgressBar"));
                var autoGainCheckBox = Assert.IsType<CheckBox>(sut.FindName("AutoGainCheckBox"));
                var limiterCheckBox = Assert.IsType<CheckBox>(sut.FindName("LimiterCheckBox"));
                var volumeSlider = Assert.IsType<Slider>(sut.FindName("VolumeSlider"));
                var volumeIncButton = Assert.IsType<Button>(sut.FindName("VolumeIncreaseButton"));
                var volumeDecButton = Assert.IsType<Button>(sut.FindName("VolumeDecreaseButton"));
                var presetsWrapPanel = Assert.IsType<WrapPanel>(sut.FindName("PresetsWrapPanel"));
                var slidersContainer = Assert.IsType<Grid>(sut.FindName("SlidersTabContainer"));
                var scaleLabels = Assert.IsType<Grid>(sut.FindName("BandScaleLabels"));
                var zeroGuideLine = Assert.IsType<Border>(sut.FindName("ZeroDbGuideLine"));
                var itemsControl = Assert.IsType<ItemsControl>(sut.FindName("BandSlidersItemsControl"));
                var curveTabBorder = Assert.IsType<Border>(sut.FindName("CurveTabBorder"));

                // Assert 1: コンパクト高で縦スクロールバーが出ず、全主要コントロールが可視領域内に収まること
                Assert.Equal(Visibility.Collapsed, rootScrollViewer.ComputedVerticalScrollBarVisibility);
                AssertWithinViewport(rootScrollViewer, preampSlider, "PREAMP スライダー（コンパクト高）");
                AssertWithinViewport(rootScrollViewer, peakMeter, "出力ピークメーター（コンパクト高）");
                AssertWithinViewport(rootScrollViewer, autoGainCheckBox, "Auto Gain（コンパクト高）");
                AssertWithinViewport(rootScrollViewer, limiterCheckBox, "Limiter（コンパクト高）");
                AssertWithinViewport(rootScrollViewer, volumeIncButton, "VOL + ボタン（コンパクト高）");
                AssertWithinViewport(rootScrollViewer, volumeSlider, "VOL スライダー（コンパクト高）");
                AssertWithinViewport(rootScrollViewer, volumeDecButton, "VOL - ボタン（コンパクト高）");
                AssertWithinViewport(rootScrollViewer, presetsWrapPanel, "プリセット操作行（コンパクト高）");
                Assert.True(sut.BandSliderHeight >= 100.0, $"コンパクト高での BandSliderHeight ({sut.BandSliderHeight:F1}) が 100px 未満です。");
                Assert.True(preampSlider.ActualHeight >= 100.0, $"コンパクト高での PREAMP スライダー高さ ({preampSlider.ActualHeight:F1}) が 100px 未満です。");
                Assert.True(volumeSlider.ActualHeight >= 100.0, $"コンパクト高での VOL スライダー高さ ({volumeSlider.ActualHeight:F1}) が 100px 未満です。");

                var expectedLabels = new[] { "31.25", "62.5", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" };
                AssertBandLabelsAndAlignment(slidersContainer, scaleLabels, zeroGuideLine, itemsControl, expectedLabels, requireMinBandWidth: false);
                for (int i = 0; i < expectedLabels.Length; i++)
                {
                    var container = Assert.IsType<ContentPresenter>(itemsControl.ItemContainerGenerator.ContainerFromIndex(i));
                    AssertWithinViewport(rootScrollViewer, container, $"バンド {expectedLabels[i]}（コンパクト高）");
                }

                double compactBandHeight = sut.BandSliderHeight;
                double compactPreampHeight = preampSlider.ActualHeight;
                double compactVolumeHeight = volumeSlider.ActualHeight;

                // Act 2: カーブタブ切替（コンパクト高）
                vm.SelectedTab = "Curve";
                hostWindow.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                // Assert 2: カーブタブでも縦スクロールバーが出ず MinHeight=140 以上で収まること
                Assert.Equal(Visibility.Collapsed, rootScrollViewer.ComputedVerticalScrollBarVisibility);
                Assert.True(curveTabBorder.ActualHeight >= 140.0, $"コンパクト高でのカーブ表示高さ ({curveTabBorder.ActualHeight:F1}) が 140px 未満です。");
                AssertWithinViewport(rootScrollViewer, curveTabBorder, "カーブ表示（コンパクト高）");
                AssertWithinViewport(rootScrollViewer, presetsWrapPanel, "プリセット操作行（カーブタブ・コンパクト高）");

                // Act 3: スライダータブに戻し、1000×650 + スペクトラム収納相当の高さへ伸長
                vm.SelectedTab = "Sliders";
                hostWindow.Height = 476;
                hostWindow.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                // Assert 3: スライダーがコンパクト高より伸長し、整列が維持されること
                Assert.Equal(Visibility.Collapsed, rootScrollViewer.ComputedVerticalScrollBarVisibility);
                Assert.True(sut.BandSliderHeight > compactBandHeight + 40.0, $"通常高でバンドスライダーが伸長していません: compact={compactBandHeight:F1}, normal={sut.BandSliderHeight:F1}");
                Assert.True(preampSlider.ActualHeight > compactPreampHeight + 40.0, $"通常高で PREAMP スライダーが伸長していません: compact={compactPreampHeight:F1}, normal={preampSlider.ActualHeight:F1}");
                Assert.True(volumeSlider.ActualHeight > compactVolumeHeight + 40.0, $"通常高で VOL スライダーが伸長していません: compact={compactVolumeHeight:F1}, normal={volumeSlider.ActualHeight:F1}");
                AssertBandLabelsAndAlignment(slidersContainer, scaleLabels, zeroGuideLine, itemsControl, expectedLabels, requireMinBandWidth: false);

                // Act 4: 最大化相当サイズへ伸長
                hostWindow.Width = 1600;
                hostWindow.Height = 860;
                hostWindow.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                // Assert 4: 上限 MaxHeight に綺麗にキャップされ整列とエラーゼロが維持されること
                Assert.Equal(Visibility.Collapsed, rootScrollViewer.ComputedVerticalScrollBarVisibility);
                Assert.True(sut.BandSliderHeight <= 240.5, $"最大化時の BandSliderHeight ({sut.BandSliderHeight:F1}) が上限 240px を超えています。");
                Assert.True(preampSlider.ActualHeight <= 240.5, $"最大化時の PREAMP スライダー高さ ({preampSlider.ActualHeight:F1}) が上限 240px を超えています。");
                Assert.True(volumeSlider.ActualHeight <= 250.5, $"最大化時の VOL スライダー高さ ({volumeSlider.ActualHeight:F1}) が上限 250px を超えています。");
                AssertBandLabelsAndAlignment(slidersContainer, scaleLabels, zeroGuideLine, itemsControl, expectedLabels, requireMinBandWidth: false);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow?.Close();
            }
        });
    }

    /// <summary>
    /// ダーク／ライト両テーマで EqualizerView を極小ウィンドウ高（950×220）で表示した際、
    /// 外枠 ScrollViewer の縦スクロールバーが自動表示され、最下部へスクロールすることで
    /// Auto Gain・Limiter・VOL - ボタン・プリセット操作行へ到達でき、BindingError が 0 件であることを検証します。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void EqualizerView_極小ウィンドウ高時_縦スクロールで下部コントロールへ到達できBindingErrorが0件であること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            var commonStylesDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml");
            var scrollBarDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/ScrollBarResources.xaml");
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
                sut.Resources.MergedDictionaries.Add(scrollBarDict);

                hostWindow = new Window
                {
                    Width = 950,
                    Height = 220,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Opacity = 0,
                    Content = sut
                };

                // Act
                hostWindow.Show();
                hostWindow.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                var rootScrollViewer = Assert.IsType<ScrollViewer>(sut.FindName("RootScrollViewer"));
                var autoGainCheckBox = Assert.IsType<CheckBox>(sut.FindName("AutoGainCheckBox"));
                var limiterCheckBox = Assert.IsType<CheckBox>(sut.FindName("LimiterCheckBox"));
                var volumeDecButton = Assert.IsType<Button>(sut.FindName("VolumeDecreaseButton"));
                var presetsWrapPanel = Assert.IsType<WrapPanel>(sut.FindName("PresetsWrapPanel"));

                // Assert 1: 縦スクロールバー表示・スクロール可能
                Assert.Equal(Visibility.Visible, rootScrollViewer.ComputedVerticalScrollBarVisibility);
                Assert.True(rootScrollViewer.ScrollableHeight > 0.0, $"ScrollableHeight ({rootScrollViewer.ScrollableHeight:F1}) が正の値ではありません。");

                // Act 2: 最下部へスクロール
                rootScrollViewer.ScrollToBottom();
                hostWindow.UpdateLayout();

                // Assert 2: 下部主要コントロールがビューポート内へ到達すること
                AssertWithinViewport(rootScrollViewer, autoGainCheckBox, "Auto Gain（極小高スクロール後）");
                AssertWithinViewport(rootScrollViewer, limiterCheckBox, "Limiter（極小高スクロール後）");
                AssertWithinViewport(rootScrollViewer, volumeDecButton, "VOL - ボタン（極小高スクロール後）");
                AssertWithinViewport(rootScrollViewer, presetsWrapPanel, "プリセット操作行（極小高スクロール後）");
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow?.Close();
            }
        });
    }

    private static void AssertWithinViewport(ScrollViewer scrollViewer, FrameworkElement element, string label)
    {
        var bounds = element.TransformToAncestor(scrollViewer)
            .TransformBounds(new Rect(new Point(0, 0), new Size(element.ActualWidth, element.ActualHeight)));

        Assert.True(
            bounds.Top >= -0.5 && bounds.Bottom <= scrollViewer.ViewportHeight + 0.5,
            $"{label} がビューポート外にはみ出しています: Top={bounds.Top:F1}, Bottom={bounds.Bottom:F1}, ViewportHeight={scrollViewer.ViewportHeight:F1}");
    }

    /// <summary>
    /// AutoEQ プリセット適用後に CachedViewHost でイコライザー画面からフォルダ画面へ遷移してスキャンを実行しても、
    /// EqualizerViewModel・ComboBox 選択・全 10 バンド・プリアンプ値が Flat へ戻らず維持されることを検証します（#1252）。
    /// </summary>
    [Fact]
    public Task EqualizerView_AutoEQ適用後にCachedViewHostでフォルダ画面へ遷移してスキャン完了してもFlatへ戻らないこと()
    {
        return WpfStaTestHelper.RunInStaThreadAsync(async () =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/DarkTheme.xaml");
            var commonStylesDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml");
            var scrollBarDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/ScrollBarResources.xaml");
            using var converterResources = WpfStaTestHelper.EnsureAppConverterResources();

            var audioEngineMock = new Mock<IAudioEngine>();
            audioEngineMock.Setup(e => e.SetEqualizerBandGainAsync(It.IsAny<int>(), It.IsAny<float>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerEnabledAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerPreampAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerLimiterEnabledAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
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

            var uiSettingsMock = new Mock<IUiSettingsService>();
            uiSettingsMock.Setup(s => s.LoadSettings()).Returns(new UiSettings());

            var legacyAudioMock = new Mock<IAudioService>();
            var eventBus = new InMemoryEventBus();
            var trackRepoMock = new Mock<ITrackRepository>();
            trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<DomainTrack>());
            var favoriteRepoMock = new Mock<IFavoriteRepository>();
            favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
            var metadataExtractorMock = new Mock<IMetadataExtractor>();
            var fileSystemMock = new Mock<IFileSystemService>();
            fileSystemMock.Setup(f => f.DirectoryExists(It.IsAny<string>())).Returns(true);
            fileSystemMock.Setup(f => f.FileExists(It.IsAny<string>())).Returns(true);
            fileSystemMock.Setup(f => f.GetFileLength(It.IsAny<string>())).Returns(4096L);
            fileSystemMock.Setup(f => f.TryGetFileMetadata(It.IsAny<string>())).Returns((DateTime.UtcNow, (long?)4096L));

            var eqAppService = new EqualizerApplicationService(audioEngineMock.Object, settingsRepoMock.Object, eventBus, legacyAudioMock.Object);
            var audioAppService = new AudioApplicationService(audioEngineMock.Object, trackRepoMock.Object, eventBus, playbackOrderStrategy: null, legacyAudioService: legacyAudioMock.Object);
            var libraryAppService = new LibraryApplicationService(trackRepoMock.Object, favoriteRepoMock.Object, metadataExtractorMock.Object, eventBus, fileSystemService: fileSystemMock.Object);

            using var eqVm = new EqualizerViewModel(eqAppService, audioAppService, eventBus, settingsMock.Object, legacyAudioMock.Object, uiSettingsService: uiSettingsMock.Object);
            await eqVm.InitializationTask;

            using var libraryVm = new LibraryViewModel(
                libraryAppService,
                legacyAudioMock.Object,
                settingsMock.Object,
                playlistViewModel: null,
                trackMetadataLoader: path => new DomainTrack(TrackId.New(), path, title: "Sine 440Hz", artist: "Test", album: "Alpha", duration: TimeSpan.FromSeconds(5)),
                fileEnumerator: _ => [@"C:\Music\Fixtures\01_Sine_440Hz.wav"],
                fileSystemService: fileSystemMock.Object,
                uiSettingsService: uiSettingsMock.Object,
                audioApplicationService: audioAppService);

            var eqView = new EqualizerView { DataContext = eqVm };
            eqView.Resources.MergedDictionaries.Add(themeDict);
            eqView.Resources.MergedDictionaries.Add(commonStylesDict);
            eqView.Resources.MergedDictionaries.Add(scrollBarDict);

            var cachedHost = new CachedViewHost { CurrentViewType = ViewType.Equalizer };
            cachedHost.Entries.Add(new CachedViewEntry
            {
                ViewType = ViewType.Equalizer,
                Template = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) }
            });
            cachedHost.Entries.Add(new CachedViewEntry
            {
                ViewType = ViewType.Folders,
                Template = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(Border)) }
            });

            Window? hostWindow = null;
            try
            {
                hostWindow = new Window
                {
                    Width = 1000,
                    Height = 700,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Opacity = 0,
                    Content = cachedHost
                };

                hostWindow.Show();
                hostWindow.UpdateLayout();

                var eqHostPresenter = Assert.IsType<ContentPresenter>(cachedHost.GetCachedView(ViewType.Equalizer));
                eqHostPresenter.Content = eqView;
                hostWindow.UpdateLayout();

                // Act 1: AutoEQ プリセット適用
                string autoEqText = """
                    Preamp: -2.0 dB
                    Filter 1: ON PK Fc 62.5 Hz Gain 3.0 dB Q 1.41
                    Filter 2: ON PK Fc 1000 Hz Gain -1.5 dB Q 1.41
                    """;
                var importResult = await eqVm.ImportAutoEqProfileTextAsync(autoEqText, "ST_AutoEQ_Test");
                Assert.True(importResult.IsSuccess);
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                var comboBox = FindVisualDescendants<ComboBox>(eqView).Single();
                Assert.Equal("ST_AutoEQ_Test", (comboBox.SelectedItem as EqualizerPreset)?.Name);
                float[] expectedGains = eqVm.Bands.Select(b => b.Gain).ToArray();

                // Act 2: CachedViewHost で Folders ビューへ遷移し、フォルダスキャンを実行・完了
                cachedHost.CurrentViewType = ViewType.Folders;
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                LibrarySyncResult scanResult = await libraryVm.LoadLibraryAsync(@"C:\Music\Fixtures");
                WpfStaTestHelper.FlushDispatcher();

                // Act 3: Equalizer ビューへ戻る
                cachedHost.CurrentViewType = ViewType.Equalizer;
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                // Assert: スキャン・ビュー切替後も ST_AutoEQ_Test と全バンド・プリアンプ・ComboBox 表示が維持されること
                Assert.Equal(1, scanResult.TotalTrackCount);
                Assert.Equal("ST_AutoEQ_Test", eqVm.SelectedPreset?.Name);
                Assert.Equal("ST_AutoEQ_Test", eqVm.ResolveDisplayPresetName());
                Assert.Equal("ST_AutoEQ_Test", (comboBox.SelectedItem as EqualizerPreset)?.Name);
                Assert.Equal(expectedGains, eqVm.Bands.Select(b => b.Gain).ToArray());
                Assert.Equal(-2.0f, eqVm.PreampDb, 3);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow?.Close();
            }
        });
    }

    /// <summary>
    /// ダーク／ライト両テーマでバンドゲイン・プリアンプ手動変更時に下部プリセット ComboBox の Custom 表示オーバーレイが即時同期し、
    /// 適用中カスタムプリセット削除時に ComboBox が空欄にならず Flat（全バンド 0.0 dB / PREAMP 0.0 dB）へ遷移することを検証します（#1254）。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public Task EqualizerView_バンドとプリアンプ手動変更およびカスタム削除時_ComboBoxオーバーレイとFlat遷移が同期すること(string themePath)
    {
        return WpfStaTestHelper.RunInStaThreadAsync(async () =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            var commonStylesDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml");
            var scrollBarDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/ScrollBarResources.xaml");
            using var converterResources = WpfStaTestHelper.EnsureAppConverterResources();

            var audioEngineMock = new Mock<IAudioEngine>();
            audioEngineMock.Setup(e => e.SetEqualizerBandGainAsync(It.IsAny<int>(), It.IsAny<float>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerEnabledAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerPreampAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerLimiterEnabledAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetVolumeAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var storedValues = new Dictionary<string, string>(StringComparer.Ordinal);
            var settingsRepoMock = new Mock<ISettingsRepository>();
            settingsRepoMock.Setup(r => r.GetValueAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string key, string? defaultValue, CancellationToken _) =>
                    storedValues.TryGetValue(key, out string? value) ? value : defaultValue);
            settingsRepoMock.Setup(r => r.SetValueAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback((string key, string value, CancellationToken _) => storedValues[key] = value)
                .Returns(Task.CompletedTask);
            settingsRepoMock.Setup(r => r.UpdateValueAsync(It.IsAny<string>(), It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string key, Func<string?, string?> updater, CancellationToken _) =>
                {
                    storedValues.TryGetValue(key, out string? current);
                    string? next = updater(current);
                    if (string.Equals(current, next, StringComparison.Ordinal))
                    {
                        return false;
                    }

                    if (next == null)
                    {
                        storedValues.Remove(key);
                    }
                    else
                    {
                        storedValues[key] = next;
                    }

                    return true;
                });

            var persistedSettings = AppSettings.Default
                .WithPlayback(p => p.WithVolume(0.5f))
                .WithEqualizer(eq => eq.WithEnableAutoGain(false));
            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => persistedSettings);
            settingsMock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
                .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => persistedSettings = update(persistedSettings))
                .Returns(Task.CompletedTask);

            var legacyAudioMock = new Mock<IAudioService>();
            var eventBus = new InMemoryEventBus();
            var trackRepoMock = new Mock<ITrackRepository>();
            var dialogServiceMock = new Mock<AudioEffector.Presentation.Services.IDialogService>();
            dialogServiceMock.Setup(d => d.ShowConfirmation(
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<AudioEffector.Presentation.Services.DialogIcon>(),
                    It.IsAny<AudioEffector.Presentation.Services.DialogButtons>(),
                    It.IsAny<bool>()))
                .Returns(true);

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

            using var vm = new EqualizerViewModel(
                eqAppService,
                audioAppService,
                eventBus,
                settingsMock.Object,
                legacyAudioMock.Object,
                dialogService: dialogServiceMock.Object);
            await vm.InitializationTask;

            Window? hostWindow = null;
            try
            {
                var sut = new EqualizerView { DataContext = vm };
                sut.Resources.MergedDictionaries.Add(themeDict);
                sut.Resources.MergedDictionaries.Add(commonStylesDict);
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

                var comboBox = Assert.IsType<ComboBox>(sut.FindName("PresetComboBox"));
                var customOverlay = Assert.IsType<Border>(sut.FindName("PresetCustomDisplayOverlay"));
                var customOverlayText = Assert.IsType<TextBlock>(sut.FindName("PresetCustomDisplayText"));

                // Assert 1: 初期 Flat 状態ではオーバーレイ非表示・ComboBox は Flat 選択
                Assert.Equal("Flat", (comboBox.SelectedItem as EqualizerPreset)?.Name);
                Assert.Equal(Visibility.Collapsed, customOverlay.Visibility);

                // Act 2: バンド手動変更 -> オーバーレイ表示で "Custom" 表示
                vm.Bands[0].Gain = 4.0f;
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                Assert.Equal(Visibility.Visible, customOverlay.Visibility);
                Assert.Equal("Custom", customOverlayText.Text);

                // Act 3: 同じ Flat プリセットを再選択 -> オーバーレイ非表示・Flat 復帰
                var flatPreset = vm.Presets.First(p => !p.IsCustom && p.Name == "Flat");
                vm.SelectPresetCommand.Execute(flatPreset);
                await Task.Delay(30);
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                Assert.Equal(Visibility.Collapsed, customOverlay.Visibility);
                Assert.Equal("Flat", (comboBox.SelectedItem as EqualizerPreset)?.Name);
                Assert.Equal(0.0f, vm.Bands[0].Gain, 3);

                // Act 4: プリアンプ手動変更 -> オーバーレイ表示で "Custom" 表示
                vm.PreampDb = -3.0f;
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                Assert.Equal(Visibility.Visible, customOverlay.Visibility);
                Assert.Equal("Custom", customOverlayText.Text);

                // Act 5: カスタムプリセット保存・適用 -> オーバーレイ非表示・ComboBox にカスタム名選択
                vm.Bands[1].Gain = 3.5f;
                await vm.SaveAsNewPresetAsync("ST_Custom_Sync");
                await Task.Delay(30);
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                Assert.Equal("ST_Custom_Sync", (comboBox.SelectedItem as EqualizerPreset)?.Name);
                Assert.Equal(Visibility.Collapsed, customOverlay.Visibility);

                // Act 6: 適用中カスタムプリセットを削除 -> ComboBox が空欄にならず即座に Flat へ遷移
                var selectedItemHistory = new List<object?>();
                comboBox.SelectionChanged += (_, _) => selectedItemHistory.Add(comboBox.SelectedItem);

                await vm.DeleteSelectedPresetAsync();
                await Task.Delay(30);
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                Assert.DoesNotContain(null, selectedItemHistory);
                Assert.NotNull(comboBox.SelectedItem);
                Assert.Equal("Flat", (comboBox.SelectedItem as EqualizerPreset)?.Name);
                Assert.Equal(Visibility.Collapsed, customOverlay.Visibility);
                Assert.All(vm.Bands, b => Assert.Equal(0.0f, b.Gain, 3));
                Assert.Equal(0.0f, vm.PreampDb, 3);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow?.Close();
            }
        });
    }

    /// <summary>
    /// 未保存編集状態（Custom 表示）で PresetComboBox ドロップダウンを開いた際、
    /// マウスクリックによる同一プリセット再選択・キーボード同一項目 Enter 再選択・別項目ハイライト移動後の Enter 確定・
    /// および Esc キャンセル閉じのすべてが意図通り動作することを検証します（#1254）。
    /// </summary>
    [Fact]
    public Task EqualizerView_未保存編集中のPresetComboBoxドロップダウン操作_マウス再選択キーボード切替およびEscキャンセルが成立すること()
    {
        return WpfStaTestHelper.RunInStaThreadAsync(async () =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/DarkTheme.xaml");
            var commonStylesDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml");
            var scrollBarDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/ScrollBarResources.xaml");
            using var converterResources = WpfStaTestHelper.EnsureAppConverterResources();

            var audioEngineMock = new Mock<IAudioEngine>();
            audioEngineMock.Setup(e => e.SetEqualizerBandGainAsync(It.IsAny<int>(), It.IsAny<float>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerEnabledAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerPreampAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerLimiterEnabledAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetVolumeAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var settingsRepoMock = new Mock<ISettingsRepository>();
            settingsRepoMock.Setup(r => r.GetValueAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string?)null);

            var persistedSettings = AppSettings.Default
                .WithPlayback(p => p.WithVolume(0.5f))
                .WithEqualizer(eq => eq.WithEnableAutoGain(false));
            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => persistedSettings);
            settingsMock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
                .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => persistedSettings = update(persistedSettings))
                .Returns(Task.CompletedTask);

            var legacyAudioMock = new Mock<IAudioService>();
            var eventBus = new InMemoryEventBus();
            var trackRepoMock = new Mock<ITrackRepository>();
            var eqAppService = new EqualizerApplicationService(audioEngineMock.Object, settingsRepoMock.Object, eventBus, legacyAudioMock.Object);
            var audioAppService = new AudioApplicationService(audioEngineMock.Object, trackRepoMock.Object, eventBus, playbackOrderStrategy: null, legacyAudioService: legacyAudioMock.Object);

            using var vm = new EqualizerViewModel(eqAppService, audioAppService, eventBus, settingsMock.Object, legacyAudioMock.Object);
            await vm.InitializationTask;

            Window? hostWindow = null;
            try
            {
                var sut = new EqualizerView { DataContext = vm };
                sut.Resources.MergedDictionaries.Add(themeDict);
                sut.Resources.MergedDictionaries.Add(commonStylesDict);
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

                var comboBox = Assert.IsType<ComboBox>(sut.FindName("PresetComboBox"));
                var customOverlay = Assert.IsType<Border>(sut.FindName("PresetCustomDisplayOverlay"));
                var flatPreset = vm.Presets.First(p => !p.IsCustom && p.Name == "Flat");
                var rockPreset = vm.Presets.First(p => !p.IsCustom && p.Name == "Rock");
                int flatIndex = vm.Presets.IndexOf(flatPreset);
                int rockIndex = vm.Presets.IndexOf(rockPreset);

                // ケース 1: 未保存編集状態でドロップダウンを開き、同一項目 Flat をマウスクリック再選択
                vm.Bands[0].Gain = 4.0f;
                vm.PreampDb = -2.5f;
                WpfStaTestHelper.FlushDispatcher();
                Assert.Equal(Visibility.Visible, customOverlay.Visibility);

                comboBox.IsDropDownOpen = true;
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                var flatItem = Assert.IsType<ComboBoxItem>(comboBox.ItemContainerGenerator.ContainerFromIndex(flatIndex));
                var clickArgs = new System.Windows.Input.MouseButtonEventArgs(
                    System.Windows.Input.Mouse.PrimaryDevice,
                    0,
                    System.Windows.Input.MouseButton.Left)
                {
                    RoutedEvent = System.Windows.Input.Mouse.PreviewMouseDownEvent,
                    Source = flatItem
                };
                flatItem.RaiseEvent(clickArgs);
                await Task.Delay(30);
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                Assert.False(comboBox.IsDropDownOpen);
                Assert.False(vm.HasUnsavedChanges);
                Assert.Equal(Visibility.Collapsed, customOverlay.Visibility);
                Assert.Equal(0.0f, vm.Bands[0].Gain, 3);
                Assert.Equal(0.0f, vm.PreampDb, 3);

                // ケース 2: 未保存編集状態でドロップダウンを開き、同一項目 Flat にフォーカスがある状態で Enter 再選択
                vm.Bands[1].Gain = 3.0f;
                WpfStaTestHelper.FlushDispatcher();
                Assert.True(vm.HasUnsavedChanges);

                comboBox.IsDropDownOpen = true;
                WpfStaTestHelper.FlushDispatcher();
                flatItem = Assert.IsType<ComboBoxItem>(comboBox.ItemContainerGenerator.ContainerFromIndex(flatIndex));
                var presentationSource = PresentationSource.FromVisual(sut);
                Assert.NotNull(presentationSource);
                var sameEnterArgs = new System.Windows.Input.KeyEventArgs(
                    System.Windows.Input.Keyboard.PrimaryDevice,
                    presentationSource!,
                    0,
                    System.Windows.Input.Key.Enter)
                {
                    RoutedEvent = UIElement.PreviewKeyDownEvent,
                    Source = flatItem
                };
                flatItem.RaiseEvent(sameEnterArgs);
                await Task.Delay(30);
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                Assert.True(sameEnterArgs.Handled);
                Assert.False(comboBox.IsDropDownOpen);
                Assert.False(vm.HasUnsavedChanges);
                Assert.Equal(0.0f, vm.Bands[1].Gain, 3);

                // ケース 3: 未保存編集状態でドロップダウンを開き、別項目 Rock へハイライト移動して Enter -> 握り潰されず Rock 確定可能であること
                vm.Bands[2].Gain = 5.0f;
                WpfStaTestHelper.FlushDispatcher();
                Assert.True(vm.HasUnsavedChanges);

                comboBox.IsDropDownOpen = true;
                WpfStaTestHelper.FlushDispatcher();
                var rockItem = Assert.IsType<ComboBoxItem>(comboBox.ItemContainerGenerator.ContainerFromIndex(rockIndex));
                var otherEnterArgs = new System.Windows.Input.KeyEventArgs(
                    System.Windows.Input.Keyboard.PrimaryDevice,
                    presentationSource!,
                    0,
                    System.Windows.Input.Key.Enter)
                {
                    RoutedEvent = UIElement.PreviewKeyDownEvent,
                    Source = rockItem
                };
                rockItem.RaiseEvent(otherEnterArgs);
                await Task.Delay(30);
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                // 別項目 Rock に対する PreviewKeyDown は Flat 強制再適用で握り潰されないこと
                Assert.False(otherEnterArgs.Handled);
                Assert.True(vm.HasUnsavedChanges);
                Assert.Equal(5.0f, vm.Bands[2].Gain, 3);

                // ケース 4: Esc キャンセル閉じ時は未保存編集状態（Custom）が維持されること
                var escArgs = new System.Windows.Input.KeyEventArgs(
                    System.Windows.Input.Keyboard.PrimaryDevice,
                    presentationSource!,
                    0,
                    System.Windows.Input.Key.Escape)
                {
                    RoutedEvent = UIElement.PreviewKeyDownEvent,
                    Source = rockItem
                };
                rockItem.RaiseEvent(escArgs);
                comboBox.IsDropDownOpen = false;
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                Assert.True(vm.HasUnsavedChanges);
                Assert.Equal(Visibility.Visible, customOverlay.Visibility);
                Assert.Equal(5.0f, vm.Bands[2].Gain, 3);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow?.Close();
            }
        });
    }

    /// <summary>
    /// ダーク／ライト両テーマでカスタムプリセット作成・選択・名称変更・削除（ST-EQ-002 手順）を実行した直後、
    /// PresetComboBox の SelectedItem および選択表示領域の実描画テキストが空欄にならず "Flat" を表示し、
    /// 削除ボタン無効化・パンくず・ステータスバー表示と一致かつ BindingError が 0 件であることを検証します（#1256）。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public Task EqualizerView_カスタムプリセット削除直後_ComboBox描画テキストとパンくずとステータスバーがFlatで一致し空欄にならないこと(string themePath)
    {
        return WpfStaTestHelper.RunInStaThreadAsync(async () =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            var commonStylesDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml");
            var scrollBarDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/ScrollBarResources.xaml");
            using var converterResources = WpfStaTestHelper.EnsureAppConverterResources();

            var audioEngineMock = new Mock<IAudioEngine>();
            audioEngineMock.Setup(e => e.SetEqualizerBandGainAsync(It.IsAny<int>(), It.IsAny<float>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerEnabledAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerPreampAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetEqualizerLimiterEnabledAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            audioEngineMock.Setup(e => e.SetVolumeAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var storedValues = new Dictionary<string, string>(StringComparer.Ordinal);
            var settingsRepoMock = new Mock<ISettingsRepository>();
            settingsRepoMock.Setup(r => r.GetValueAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string key, string? defaultValue, CancellationToken _) =>
                    storedValues.TryGetValue(key, out string? value) ? value : defaultValue);
            settingsRepoMock.Setup(r => r.SetValueAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback((string key, string value, CancellationToken _) => storedValues[key] = value)
                .Returns(Task.CompletedTask);
            settingsRepoMock.Setup(r => r.UpdateValueAsync(It.IsAny<string>(), It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string key, Func<string?, string?> updater, CancellationToken _) =>
                {
                    storedValues.TryGetValue(key, out string? current);
                    string? next = updater(current);
                    if (string.Equals(current, next, StringComparison.Ordinal))
                    {
                        return false;
                    }

                    if (next == null)
                    {
                        storedValues.Remove(key);
                    }
                    else
                    {
                        storedValues[key] = next;
                    }

                    return true;
                });

            var persistedSettings = AppSettings.Default.WithPlayback(p => p.WithVolume(0.5f));
            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => persistedSettings);
            settingsMock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
                .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => persistedSettings = update(persistedSettings))
                .Returns(Task.CompletedTask);

            var legacyAudioMock = new Mock<IAudioService>();
            var eventBus = new InMemoryEventBus();
            var trackRepoMock = new Mock<ITrackRepository>();
            var dialogServiceMock = new Mock<AudioEffector.Presentation.Services.IDialogService>();
            dialogServiceMock.Setup(d => d.ShowConfirmation(
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<AudioEffector.Presentation.Services.DialogIcon>(),
                    It.IsAny<AudioEffector.Presentation.Services.DialogButtons>(),
                    It.IsAny<bool>()))
                .Returns(true);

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

            using var vm = new EqualizerViewModel(
                eqAppService,
                audioAppService,
                eventBus,
                settingsMock.Object,
                legacyAudioMock.Object,
                dialogService: dialogServiceMock.Object);
            await vm.InitializationTask;

            // MainViewModel を介さず EqualizerViewModel に連動するパンくず・ステータスバー相当の一貫性も同時検証するため、
            // 実際の IBreadcrumbContext アダプター経由の BreadcrumbBarViewModel を接続する
            var breadcrumbContext = new EqualizerOnlyBreadcrumbContext(vm);
            using var breadcrumbVm = new BreadcrumbBarViewModel(breadcrumbContext);

            Window? hostWindow = null;
            try
            {
                var sut = new EqualizerView { DataContext = vm };
                sut.Resources.MergedDictionaries.Add(themeDict);
                sut.Resources.MergedDictionaries.Add(commonStylesDict);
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

                var comboBox = Assert.IsType<ComboBox>(sut.FindName("PresetComboBox"));
                var customOverlay = Assert.IsType<Border>(sut.FindName("PresetCustomDisplayOverlay"));
                var deleteButton = Assert.IsType<Button>(sut.FindName("DeletePresetButton"));

                // Act 1: カスタムプリセットを作成・選択・名称変更
                vm.Bands[0].Gain = 5.0f;
                await vm.SaveAsNewPresetAsync("ST_EQ_002_Temp");
                await Task.Delay(30);
                await vm.RenameSelectedPresetAsync("ST_EQ_002_Target");
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                Assert.True(deleteButton.IsEnabled);
                Assert.Equal("ST_EQ_002_Target", (comboBox.SelectedItem as EqualizerPreset)?.Name);
                Assert.Equal("ST_EQ_002_Target", breadcrumbVm.Items[^1].Label);

                // Act 2: DELETE ボタンコマンド経由で削除実行
                var selectionHistory = new List<object?>();
                comboBox.SelectionChanged += (_, _) => selectionHistory.Add(comboBox.SelectedItem);

                Assert.True(deleteButton.Command!.CanExecute(null));
                await vm.DeleteSelectedPresetAsync();
                await Task.Delay(30);
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                // Assert: ComboBox が一瞬も null（空欄）にならず、実描画テキストも "Flat"、
                // 削除ボタン無効化・パンくず一致・BindingError 0 件であること
                EqualizerPreset flatInPresets = Assert.Single(vm.Presets, p => !p.IsCustom && p.Name == "Flat");
                Assert.DoesNotContain(null, selectionHistory);
                Assert.Same(flatInPresets, comboBox.SelectedItem);
                Assert.Same(flatInPresets, comboBox.SelectionBoxItem);
                Assert.Equal(Visibility.Collapsed, customOverlay.Visibility);

                var contentPresenter = Assert.IsType<ContentPresenter>(comboBox.Template.FindName("contentPresenter", comboBox));
                var renderedText = Assert.Single(FindVisualDescendants<TextBlock>(contentPresenter));
                Assert.Equal("Flat", renderedText.Text);

                Assert.Equal("Flat", breadcrumbVm.Items[^1].Label);
                Assert.Equal("Flat", vm.DisplayPresetName);
                Assert.Equal("Flat", vm.ResolveDisplayPresetName());
                Assert.False(deleteButton.IsEnabled);
                Assert.Equal("デフォルトプリセットは削除できません", deleteButton.ToolTip);
                Assert.All(vm.Bands, b => Assert.Equal(0.0f, b.Gain, 3));
                Assert.Equal(0.0f, vm.PreampDb, 3);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                breadcrumbContext.Dispose();
                hostWindow?.Close();
            }
        });
    }

    private sealed class EqualizerOnlyBreadcrumbContext : IBreadcrumbContext, IDisposable
    {
        private readonly EqualizerViewModel _equalizer;

        public EqualizerOnlyBreadcrumbContext(EqualizerViewModel equalizer)
        {
            _equalizer = equalizer;
            _equalizer.PropertyChanged += OnEqualizerPropertyChanged;
        }

        public ViewType CurrentViewType => ViewType.Equalizer;
        public bool IsBreadcrumbVisible => true;
        public Album? CurrentAlbum => null;
        public IReadOnlyList<Album> Albums => Array.Empty<Album>();
        public UserPlaylist? SelectedPlaylist => null;
        public string CurrentPlaylistName => string.Empty;
        public IReadOnlyList<UserPlaylist> UserPlaylists => Array.Empty<UserPlaylist>();
        public ArtistGroup? SelectedArtist => null;
        public IReadOnlyList<ArtistGroup> Artists => Array.Empty<ArtistGroup>();
        public string CurrentFolderPath => string.Empty;
        public MainViewModel.DeviceViewModel? SelectedDevice => null;
        public IReadOnlyList<MainViewModel.DeviceViewModel> ConnectedDevices => Array.Empty<MainViewModel.DeviceViewModel>();
        public string CurrentDevicePath => string.Empty;
        public EqualizerPreset? SelectedEqualizerPreset => _equalizer.SelectedPreset;
        public bool IsEqualizerCustom => _equalizer.IsCustom;
        public bool IsEqualizerUnsavedCustom => _equalizer.HasUnsavedChanges;
        public IReadOnlyList<EqualizerPreset> EqualizerPresets => _equalizer.Presets;

        public event EventHandler? StateChanged;

        public void SwitchView(ViewType viewType) { }
        public void NavigateToAlbumDetail(Album album) { }
        public void SelectPlaylist(UserPlaylist playlist) { }
        public void ShowPlaylistSelector() { }
        public void SelectArtist(ArtistGroup? artist) { }
        public void NavigateFolderPath(string path) { }
        public void SelectDevice(MainViewModel.DeviceViewModel device) { }
        public void NavigateDevicePath(string path) { }
        public void SelectEqualizerPreset(EqualizerPreset preset) => _equalizer.SelectPresetCommand.Execute(preset);

        private void OnEqualizerPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(EqualizerViewModel.SelectedPreset)
                or nameof(EqualizerViewModel.IsCustom)
                or nameof(EqualizerViewModel.HasUnsavedChanges))
            {
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public void Dispose()
        {
            _equalizer.PropertyChanged -= OnEqualizerPropertyChanged;
        }
    }
}
