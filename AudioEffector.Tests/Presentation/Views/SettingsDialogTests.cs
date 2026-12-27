using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Settings;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="SettingsDialog"/> の右側コンテンツ領域のスクロール構造およびカテゴリ切替挙動を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class SettingsDialogTests
{
    private static SettingsViewModel CreateViewModel()
    {
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var audioServiceMock = new Mock<IAudioService>();
        return new SettingsViewModel(settingsServiceMock.Object, audioServiceMock.Object);
    }

    private static IEnumerable<T> FindLogicalChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent))
        {
            if (child is DependencyObject depObj)
            {
                if (depObj is T match)
                {
                    yield return match;
                }

                foreach (var descendant in FindLogicalChildren<T>(depObj))
                {
                    yield return descendant;
                }
            }
        }
    }

    /// <summary>
    /// 右側コンテンツ領域が単一の ScrollViewer で構成され、二重スクロールが存在しないことを検証します。
    /// </summary>
    [Fact]
    public void ScrollViewer構成_設定画面初期化時_右側領域が単一ScrollViewerで構成され二重スクロールがないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var vm = CreateViewModel();

            // Act
            var sut = new SettingsDialog(vm);
            var scrollViewers = FindLogicalChildren<ScrollViewer>(sut).ToList();

            // Assert
            var contentScrollViewer = Assert.Single(scrollViewers);
            Assert.Equal("SettingsContentScrollViewer", contentScrollViewer.Name);
            Assert.Equal(ScrollBarVisibility.Auto, contentScrollViewer.VerticalScrollBarVisibility);
            Assert.Equal(ScrollBarVisibility.Disabled, contentScrollViewer.HorizontalScrollBarVisibility);
        });
    }

    /// <summary>
    /// ウィンドウ高さを縮めた状態で各カテゴリを表示した際、コンテンツが縦スクロール可能になりバインディングエラーが発生しないことを検証します。
    /// </summary>
    [Theory]
    [InlineData("一般")]
    [InlineData("外観・背景")]
    [InlineData("オーディオデバイス")]
    [InlineData("エフェクト・再生")]
    [InlineData("ショートカット")]
    [InlineData("データ管理・その他")]
    public void スクロール可能状態_画面高さが不足する各カテゴリ表示時_ScrollableHeightが正かつバインディングエラーがないこと(string category)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var vm = CreateViewModel();
            vm.SelectedCategory = category;

            var sut = new SettingsDialog(vm)
            {
                Width = 800,
                Height = 260
            };

            // Act
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 200));
            rootContent.Arrange(new Rect(0, 0, 760, 200));
            rootContent.UpdateLayout();

            var contentScrollViewer = FindLogicalChildren<ScrollViewer>(sut).Single();

            // Assert
            Assert.True(
                contentScrollViewer.ScrollableHeight > 0,
                $"カテゴリ「{category}」で縦スクロール可能であるべきです (ExtentHeight={contentScrollViewer.ExtentHeight}, ViewportHeight={contentScrollViewer.ViewportHeight})");
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// プレースホルダー表示となる未定義カテゴリを選択した際、バインディングエラーが発生せず不要なスクロール領域が生じないことを検証します。
    /// </summary>
    [Fact]
    public void プレースホルダーカテゴリ_未定義カテゴリ選択時_バインディングエラーがなく不要なスクロールが出ないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var vm = CreateViewModel();
            vm.SelectedCategory = "未実装カテゴリ";

            var sut = new SettingsDialog(vm);

            // Act
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 520));
            rootContent.Arrange(new Rect(0, 0, 760, 520));
            rootContent.UpdateLayout();

            var contentScrollViewer = FindLogicalChildren<ScrollViewer>(sut).Single();

            // Assert
            Assert.Equal(0, contentScrollViewer.ScrollableHeight);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 通常ウィンドウサイズ（800×600相当）で項目数が収まるカテゴリを表示した際、ScrollableHeight が 0 となることを検証します。
    /// </summary>
    [Fact]
    public void 非スクロール状態_通常ウィンドウ高さで項目が少ないカテゴリ表示時_ScrollableHeightが0であること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var vm = CreateViewModel();
            vm.SelectedCategory = "オーディオデバイス";

            var sut = new SettingsDialog(vm);

            // Act
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 520));
            rootContent.Arrange(new Rect(0, 0, 760, 520));
            rootContent.UpdateLayout();

            var contentScrollViewer = FindLogicalChildren<ScrollViewer>(sut).Single();

            // Assert
            Assert.Equal(0, contentScrollViewer.ScrollableHeight);
        });
    }

    /// <summary>
    /// スクロール後に別カテゴリへ切り替えた際、スクロール位置が先頭（VerticalOffset == 0）へリセットされることを検証します。
    /// </summary>
    [Fact]
    public void カテゴリ切替_下方向へスクロール後に別カテゴリを選択時_スクロール位置が先頭へリセットされること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var vm = CreateViewModel();
            vm.SelectedCategory = "ショートカット";

            var sut = new SettingsDialog(vm);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 200));
            rootContent.Arrange(new Rect(0, 0, 760, 200));
            rootContent.UpdateLayout();

            var contentScrollViewer = FindLogicalChildren<ScrollViewer>(sut).Single();
            var categoryListBox = FindLogicalChildren<ListBox>(sut).Single();

            contentScrollViewer.ScrollToVerticalOffset(100);
            contentScrollViewer.UpdateLayout();
            Assert.True(contentScrollViewer.VerticalOffset > 0);

            // Act
            categoryListBox.SelectedItem = "一般";
            contentScrollViewer.UpdateLayout();

            // Assert
            Assert.Equal(0, contentScrollViewer.VerticalOffset);
        });
    }

    /// <summary>
    /// 一般カテゴリに「画面最小化時にコンパクトプレイヤーを表示しない」チェックボックスが配置されており、
    /// チェック操作が SettingsViewModel.DisableMiniPlayerOnMinimize へ TwoWay 反映されバインディングエラーが発生しないことを検証します。
    /// </summary>
    [Fact]
    public void 一般カテゴリ_最小化時コンパクトプレイヤー非表示チェックボックス操作時_ViewModelへ双方向反映されバインディングエラーがないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var vm = CreateViewModel();
            vm.SelectedCategory = "一般";

            var sut = new SettingsDialog(vm);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 520));
            rootContent.Arrange(new Rect(0, 0, 760, 520));
            rootContent.UpdateLayout();

            var checkBox = FindLogicalChildren<CheckBox>(sut)
                .Single(cb => Equals(cb.Content, "画面最小化時にコンパクトプレイヤーを表示しない"));

            // Act
            Assert.False(checkBox.IsChecked);
            checkBox.IsChecked = true;
            rootContent.UpdateLayout();

            // Assert
            Assert.True(vm.DisableMiniPlayerOnMinimize);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 一般カテゴリにミニプレイヤーのデザイン選択コンボボックスとアルバムアート回転チェックボックスが配置されており、
    /// 正方形デザイン選択時のみ回転チェックボックスが有効化され、双方向反映およびバインディングエラー0件であることを検証します。
    /// </summary>
    [Fact]
    public void 一般カテゴリ_ミニプレイヤーデザインと回転設定操作時_ViewModelへ双方向反映され有効状態が連動しバインディングエラーがないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var vm = CreateViewModel();
            vm.SelectedCategory = "一般";

            var sut = new SettingsDialog(vm);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 520));
            rootContent.Arrange(new Rect(0, 0, 760, 520));
            rootContent.UpdateLayout();

            var designComboBox = Assert.IsType<ComboBox>(sut.FindName("MiniPlayerDesignStyleComboBox"));
            var rotateCheckBox = Assert.IsType<CheckBox>(sut.FindName("MiniPlayerRotateAlbumArtCheckBox"));

            // Act & Assert: 初期状態は横長（標準）のため回転チェックボックスは無効
            Assert.Equal("横長（標準）", designComboBox.SelectedItem);
            Assert.False(rotateCheckBox.IsEnabled);
            Assert.True(rotateCheckBox.IsChecked);

            // Act: 正方形デザインへ切替 → 回転チェックボックスが有効化される
            designComboBox.SelectedItem = "正方形（アルバムアート）";
            rootContent.UpdateLayout();
            Assert.Equal("正方形（アルバムアート）", vm.SelectedMiniPlayerDesignStyle);
            Assert.True(rotateCheckBox.IsEnabled);

            // Act: 回転チェックボックスを OFF へ変更
            rotateCheckBox.IsChecked = false;
            rootContent.UpdateLayout();

            // Assert
            Assert.False(vm.MiniPlayerRotateAlbumArt);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// データ管理・その他カテゴリに「転送時に MP4 を M4A に変換する」チェックボックスが配置されており、
    /// チェック操作が SettingsViewModel.ConvertMp4ToM4a へ TwoWay 反映されバインディングエラーが発生しないことを検証します。
    /// </summary>
    [Fact]
    public void データ管理その他カテゴリ_MP4からM4A変換チェックボックス操作時_ViewModelへ双方向反映されバインディングエラーがないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var vm = CreateViewModel();
            vm.SelectedCategory = "データ管理・その他";

            var sut = new SettingsDialog(vm);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 520));
            rootContent.Arrange(new Rect(0, 0, 760, 520));
            rootContent.UpdateLayout();

            var checkBox = FindLogicalChildren<CheckBox>(sut)
                .Single(cb => Equals(cb.Content, "転送時に MP4 を M4A に変換する"));

            // Act
            Assert.False(checkBox.IsChecked);
            checkBox.IsChecked = true;
            rootContent.UpdateLayout();

            // Assert
            Assert.True(vm.ConvertMp4ToM4a);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// データ管理・その他カテゴリに「転送時に FLAC を MP3 に変換してデータ量を削減する」チェックボックスが配置されており、
    /// チェック操作が SettingsViewModel.ConvertFlacToMp3 へ TwoWay 反映されバインディングエラーが発生しないことを検証します。
    /// </summary>
    [Fact]
    public void データ管理その他カテゴリ_FLACからMP3変換チェックボックス操作時_ViewModelへ双方向反映されバインディングエラーがないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var vm = CreateViewModel();
            vm.SelectedCategory = "データ管理・その他";

            var sut = new SettingsDialog(vm);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 520));
            rootContent.Arrange(new Rect(0, 0, 760, 520));
            rootContent.UpdateLayout();

            var checkBox = FindLogicalChildren<CheckBox>(sut)
                .Single(cb => Equals(cb.Content, "転送時に FLAC を MP3 に変換してデータ量を削減する"));

            // Act
            Assert.False(checkBox.IsChecked);
            checkBox.IsChecked = true;
            rootContent.UpdateLayout();

            // Assert
            Assert.True(vm.ConvertFlacToMp3);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// データ管理・その他カテゴリにデータ保存先パス表示（読み取り専用）と「参照...」「リセット」ボタンが配置され、バインディングエラー 0 件で描画されることを検証します。
    /// </summary>
    [Fact]
    public void データ管理その他カテゴリ_データ保存先設定コントロール配置時_読み取り専用表示とコマンド接続が正常でバインディングエラーがないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var vm = CreateViewModel();
            vm.SelectedCategory = "データ管理・その他";

            var sut = new SettingsDialog(vm);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);

            // Act
            rootContent.Measure(new Size(760, 520));
            rootContent.Arrange(new Rect(0, 0, 760, 520));
            rootContent.UpdateLayout();

            var pathTextBox = Assert.IsType<TextBox>(sut.FindName("DataDirectoryPathTextBox"));
            var browseButton = Assert.IsType<Button>(sut.FindName("BrowseDataDirectoryButton"));
            var resetButton = Assert.IsType<Button>(sut.FindName("ResetDataDirectoryButton"));

            // Assert
            Assert.True(pathTextBox.IsReadOnly);
            Assert.Equal(vm.DataDirectoryPath, pathTextBox.Text);
            Assert.Same(vm.BrowseDataDirectoryCommand, browseButton.Command);
            Assert.Same(vm.ResetDataDirectoryCommand, resetButton.Command);
            Assert.False(resetButton.IsEnabled);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 実 WPF ウィンドウ上でデータ保存先をカスタムパスへ変更およびリセットした直後、
    /// 追加のユーザー入力なしで ResetDataDirectoryButton.IsEnabled が false→true→false へ即時遷移することを検証します。
    /// </summary>
    [Fact]
    public void データ管理その他カテゴリ_保存先変更およびリセット直後_リセットボタンのIsEnabledが即時遷移すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var settingsServiceMock = new Mock<ISettingsService>();
            settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
            var audioServiceMock = new Mock<IAudioService>();
            var vm = new SettingsViewModel(
                settingsServiceMock.Object,
                audioServiceMock.Object,
                dataDirectoryProvider: null,
                dataDirectoryMigrationService: null,
                folderPicker: _ => @"D:\CustomAudioData",
                migrationPrompt: (_, _, _) => DataMigrationChoice.Copy,
                messageNotifier: (_, _, _) => { });
            vm.SelectedCategory = "データ管理・その他";

            var sut = new SettingsDialog(vm)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000,
                Top = -10000,
                ShowActivated = false,
                ShowInTaskbar = false,
            };

            try
            {
                sut.Show();
                sut.UpdateLayout();

                var pathTextBox = Assert.IsType<TextBox>(sut.FindName("DataDirectoryPathTextBox"));
                var resetButton = Assert.IsType<Button>(sut.FindName("ResetDataDirectoryButton"));
                Assert.False(resetButton.IsEnabled);

                // Act 1: カスタムフォルダへ変更
                vm.BrowseDataDirectoryCommand.Execute(null);
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                    System.Windows.Threading.DispatcherPriority.Background,
                    new Action(() => { }));
                sut.UpdateLayout();

                // Assert 1
                Assert.Equal(@"D:\CustomAudioData", pathTextBox.Text);
                Assert.True(resetButton.IsEnabled);

                // Act 2: リセット実行
                vm.ResetDataDirectoryCommand.Execute(null);
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                    System.Windows.Threading.DispatcherPriority.Background,
                    new Action(() => { }));
                sut.UpdateLayout();

                // Assert 2
                Assert.False(resetButton.IsEnabled);
            }
            finally
            {
                sut.Close();
            }
        });
    }

    /// <summary>
    /// データ管理・その他カテゴリにログレベル選択・ログ保存先パス表示・参照/リセット/フォルダを開くボタンが配置され、
    /// 実 WPF ウィンドウ上でカスタム変更・リセット時の ResetLogDirectoryButton.IsEnabled 遷移およびバインディングエラー 0 件であることを検証します。
    /// </summary>
    [Fact]
    public void データ管理その他カテゴリ_ログ出力設定操作時_双方向反映とリセットボタン活性遷移が正常でバインディングエラーがないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var settingsServiceMock = new Mock<ISettingsService>();
            settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
            var audioServiceMock = new Mock<IAudioService>();
            var vm = new SettingsViewModel(
                settingsServiceMock.Object,
                audioServiceMock.Object,
                dataDirectoryProvider: null,
                dataDirectoryMigrationService: null,
                folderPicker: _ => @"D:\CustomLogFolder",
                migrationPrompt: null,
                messageNotifier: (_, _, _) => { },
                logConfigurationManager: null,
                folderOpener: _ => { });
            vm.SelectedCategory = "データ管理・その他";

            var sut = new SettingsDialog(vm)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000,
                Top = -10000,
                ShowActivated = false,
                ShowInTaskbar = false,
            };

            try
            {
                sut.Show();
                sut.UpdateLayout();

                var levelComboBox = Assert.IsType<ComboBox>(sut.FindName("LogLevelComboBox"));
                var logPathTextBox = Assert.IsType<TextBox>(sut.FindName("LogDirectoryPathTextBox"));
                var browseLogButton = Assert.IsType<Button>(sut.FindName("BrowseLogDirectoryButton"));
                var resetLogButton = Assert.IsType<Button>(sut.FindName("ResetLogDirectoryButton"));
                var openLogButton = Assert.IsType<Button>(sut.FindName("OpenLogFolderButton"));

                Assert.Equal("Info", levelComboBox.SelectedItem);
                Assert.True(logPathTextBox.IsReadOnly);
                Assert.Same(vm.BrowseLogDirectoryCommand, browseLogButton.Command);
                Assert.Same(vm.ResetLogDirectoryCommand, resetLogButton.Command);
                Assert.Same(vm.OpenLogFolderCommand, openLogButton.Command);
                Assert.False(resetLogButton.IsEnabled);

                // Act 1: ログレベル変更 + カスタムログ保存先変更
                levelComboBox.SelectedItem = "Debug";
                vm.BrowseLogDirectoryCommand.Execute(null);
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                    System.Windows.Threading.DispatcherPriority.Background,
                    new Action(() => { }));
                sut.UpdateLayout();

                // Assert 1
                Assert.Equal("Debug", vm.SelectedLogLevel);
                Assert.Equal(@"D:\CustomLogFolder", logPathTextBox.Text);
                Assert.True(resetLogButton.IsEnabled);

                // Act 2: ログ保存先リセット
                vm.ResetLogDirectoryCommand.Execute(null);
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                    System.Windows.Threading.DispatcherPriority.Background,
                    new Action(() => { }));
                sut.UpdateLayout();

                // Assert 2
                Assert.False(resetLogButton.IsEnabled);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                sut.Close();
            }
        });
    }

    /// <summary>
    /// データ管理・その他カテゴリの機器転送設定に .lrc 同梱転送の 3 種別チェックボックスが配置されており、
    /// 各チェック操作が SettingsViewModel へ TwoWay 反映されバインディングエラー 0 件であることを検証します。
    /// </summary>
    [Fact]
    public void データ管理その他カテゴリ_LRC同梱転送チェックボックス3種操作時_ViewModelへ双方向反映されバインディングエラーがないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var vm = CreateViewModel();
            vm.SelectedCategory = "データ管理・その他";

            var sut = new SettingsDialog(vm);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 520));
            rootContent.Arrange(new Rect(0, 0, 760, 520));
            rootContent.UpdateLayout();

            var manualCheckBox = Assert.IsType<CheckBox>(sut.FindName("TransferManualLrcFilesCheckBox"));
            var textAlignedCheckBox = Assert.IsType<CheckBox>(sut.FindName("TransferTextAlignedLrcFilesCheckBox"));
            var transcribedCheckBox = Assert.IsType<CheckBox>(sut.FindName("TransferTranscribedLrcFilesCheckBox"));

            // Act
            Assert.False(manualCheckBox.IsChecked);
            Assert.False(textAlignedCheckBox.IsChecked);
            Assert.False(transcribedCheckBox.IsChecked);

            manualCheckBox.IsChecked = true;
            textAlignedCheckBox.IsChecked = true;
            transcribedCheckBox.IsChecked = true;
            rootContent.UpdateLayout();

            // Assert
            Assert.True(vm.TransferManualLrcFiles);
            Assert.True(vm.TransferTextAlignedLrcFiles);
            Assert.True(vm.TransferTranscribedLrcFiles);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// データ管理・その他カテゴリに「再生履歴・リスニング統計をすべてリセット」ボタンが配置され、
    /// ListeningStatsApplicationService 注入時のみ有効化されバインディングエラー 0 件であることを検証します。
    /// </summary>
    [Fact]
    public void データ管理その他カテゴリ_再生履歴リスニング統計リセットボタン配置時_サービス注入有無で活性切替されバインディングエラーがないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange: サービス未注入
            using var listener = new BindingErrorTraceListener();
            var vmWithoutService = CreateViewModel();
            vmWithoutService.SelectedCategory = "データ管理・その他";

            var dialogWithoutService = new SettingsDialog(vmWithoutService);
            var rootWithoutService = Assert.IsAssignableFrom<FrameworkElement>(dialogWithoutService.Content);
            rootWithoutService.Measure(new Size(760, 520));
            rootWithoutService.Arrange(new Rect(0, 0, 760, 520));
            rootWithoutService.UpdateLayout();

            var disabledButton = Assert.IsType<Button>(dialogWithoutService.FindName("ResetListeningStatsButton"));

            // Arrange: サービス注入あり
            var settingsServiceMock = new Mock<ISettingsService>();
            settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
            var audioServiceMock = new Mock<IAudioService>();
            var statsRepoMock = new Mock<IListeningStatsRepository>();
            statsRepoMock.Setup(r => r.GetAllTrackStatsAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<TrackListeningStat>());
            statsRepoMock.Setup(r => r.GetPlayRecordsAsync(It.IsAny<StatsDateRange?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<TrackPlayRecord>());
            using var statsService = new ListeningStatsApplicationService(statsRepoMock.Object, audioServiceMock.Object);
            var vmWithService = new SettingsViewModel(
                settingsServiceMock.Object,
                audioServiceMock.Object,
                listeningStatsService: statsService);
            vmWithService.SelectedCategory = "データ管理・その他";

            var dialogWithService = new SettingsDialog(vmWithService);
            var rootWithService = Assert.IsAssignableFrom<FrameworkElement>(dialogWithService.Content);
            rootWithService.Measure(new Size(760, 520));
            rootWithService.Arrange(new Rect(0, 0, 760, 520));
            rootWithService.UpdateLayout();

            var enabledButton = Assert.IsType<Button>(dialogWithService.FindName("ResetListeningStatsButton"));
            var noteTextBlock = Assert.IsType<TextBlock>(dialogWithService.FindName("ResetListeningStatsNoteTextBlock"));

            // Assert
            Assert.Same(vmWithoutService.ResetListeningStatsCommand, disabledButton.Command);
            Assert.False(disabledButton.IsEnabled);
            Assert.Same(vmWithService.ResetListeningStatsCommand, enabledButton.Command);
            Assert.True(enabledButton.IsEnabled);
            Assert.Contains("音楽ファイル本体・プレイリスト・お気に入りには影響しません", noteTextBlock.Text);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 一般カテゴリの「ライブラリ表示設定」にアルバム一覧のアートサイズ ComboBox が配置され、
    /// 選択変更が SettingsViewModel へ反映されバインディングエラー 0 件であることを検証します。
    /// </summary>
    [Fact]
    public void 一般カテゴリ_アルバム一覧アートサイズComboBox配置時_選択変更がViewModelへ反映されバインディングエラーがないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var vm = CreateViewModel();
            vm.SelectedCategory = "一般";

            AlbumArtGridSize? notifiedSize = null;
            vm.AlbumArtSizeChanged += size => notifiedSize = size;

            var sut = new SettingsDialog(vm);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 520));
            rootContent.Arrange(new Rect(0, 0, 760, 520));
            rootContent.UpdateLayout();

            var comboBox = Assert.IsType<ComboBox>(sut.FindName("AlbumArtSizeComboBox"));

            // Act
            Assert.Equal("中 (標準 130px)", comboBox.SelectedItem);
            comboBox.SelectedItem = "特大 (210px)";
            rootContent.UpdateLayout();

            // Assert
            Assert.Equal(4, comboBox.Items.Count);
            Assert.Equal("特大 (210px)", vm.SelectedAlbumArtSize);
            Assert.Equal(AlbumArtGridSize.ExtraLarge, notifiedSize);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// エフェクト・再生カテゴリの「再生設定」に次アルバム自動移行チェックボックスと補足説明テキストが配置され、
    /// チェック操作が SettingsViewModel.AutoPlayNextAlbum へ双方向反映されバインディングエラー 0 件であることを検証します。
    /// </summary>
    [Fact]
    public void エフェクト再生カテゴリ_次アルバム自動移行チェックボックス操作時_ViewModelへ双方向反映されバインディングエラーがないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var vm = CreateViewModel();
            vm.SelectedCategory = "エフェクト・再生";

            bool? notifiedValue = null;
            vm.AutoPlayNextAlbumChanged += value => notifiedValue = value;

            var sut = new SettingsDialog(vm);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 520));
            rootContent.Arrange(new Rect(0, 0, 760, 520));
            rootContent.UpdateLayout();

            var checkBox = Assert.IsType<CheckBox>(sut.FindName("AutoPlayNextAlbumCheckBox"));
            var noteTextBlock = Assert.IsType<TextBlock>(sut.FindName("AutoPlayNextAlbumNoteTextBlock"));

            // Act
            Assert.True(checkBox.IsChecked);
            checkBox.IsChecked = false;
            rootContent.UpdateLayout();

            // Assert
            Assert.Equal("アルバム再生終了後に次のアルバムへ自動移行する（再生キューに追加）", checkBox.Content);
            Assert.Contains("次のアルバムをキューに追加せず、再生を停止します", noteTextBlock.Text);
            Assert.False(vm.AutoPlayNextAlbum);
            Assert.Equal(false, notifiedValue);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 一般カテゴリの「起動設定」に MCP 起動時の既定起動モード ComboBox と補足テキストが配置され、
    /// 選択変更が SettingsViewModel.SelectedMcpLaunchMode へ双方向反映されバインディングエラー 0 件であることを検証します。
    /// </summary>
    [Fact]
    public void 一般カテゴリ_MCP既定起動モードComboBox配置時_選択変更がViewModelへ双方向反映されバインディングエラーがないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var persistedSystemSettings = SystemAppSettings.Default;
            var settingsServiceMock = new Mock<ISettingsService>();
            settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default);
            settingsServiceMock.Setup(s => s.LoadSystemSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => persistedSystemSettings);
            settingsServiceMock
                .Setup(s => s.UpdateSystemSettingsAsync(It.IsAny<Func<SystemAppSettings, SystemAppSettings>>(), It.IsAny<CancellationToken>()))
                .Callback<Func<SystemAppSettings, SystemAppSettings>, CancellationToken>((update, _) => persistedSystemSettings = update(persistedSystemSettings))
                .Returns(Task.CompletedTask);
            var audioServiceMock = new Mock<IAudioService>();
            var vm = new SettingsViewModel(settingsServiceMock.Object, audioServiceMock.Object);
            vm.SelectedCategory = "一般";

            var sut = new SettingsDialog(vm);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 520));
            rootContent.Arrange(new Rect(0, 0, 760, 520));
            rootContent.UpdateLayout();

            var comboBox = Assert.IsType<ComboBox>(sut.FindName("McpDefaultLaunchModeComboBox"));
            var noteTextBlock = Assert.IsType<TextBlock>(sut.FindName("McpDefaultLaunchModeNoteTextBlock"));

            // Act
            Assert.Equal(2, comboBox.Items.Count);
            Assert.Equal("ミニプレイヤーで起動", comboBox.SelectedItem);
            comboBox.SelectedItem = "通常画面で起動";
            rootContent.UpdateLayout();

            // Assert
            Assert.Equal("通常画面で起動", vm.SelectedMcpLaunchMode);
            Assert.Equal(McpLaunchMode.Normal, persistedSystemSettings.McpDefaultLaunchMode);
            Assert.Contains("launch_app", noteTextBlock.Text);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 外観・背景カテゴリにタブ選択・背景タイプ・カスタム画像参照・不透明度/ぼかしスライダー・プレビュー枠が配置され、
    /// 背景タイプ切替で活性状態が連動しバインディングエラー 0 件であることを検証します。
    /// </summary>
    [Fact]
    public void 外観背景カテゴリ_背景設定コントロール配置時_背景タイプ切替で活性連動しバインディングエラーがないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var persistedUiSettings = new UiSettings();
            var settingsServiceMock = new Mock<ISettingsService>();
            settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
            var uiSettingsServiceMock = new Mock<IUiSettingsService>();
            uiSettingsServiceMock.Setup(s => s.LoadSettings()).Returns(() => persistedUiSettings);
            uiSettingsServiceMock
                .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
                .Callback<Action<UiSettings>>(update => update(persistedUiSettings));
            var audioServiceMock = new Mock<IAudioService>();
            var vm = new SettingsViewModel(settingsServiceMock.Object, audioServiceMock.Object, uiSettingsService: uiSettingsServiceMock.Object);
            vm.SelectedCategory = "外観・背景";

            var sut = new SettingsDialog(vm);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 560));
            rootContent.Arrange(new Rect(0, 0, 760, 560));
            rootContent.UpdateLayout();

            var targetComboBox = Assert.IsType<ComboBox>(sut.FindName("TabBackgroundTargetComboBox"));
            var typeComboBox = Assert.IsType<ComboBox>(sut.FindName("TabBackgroundTypeComboBox"));
            var imagePathTextBox = Assert.IsType<TextBox>(sut.FindName("TabBackgroundImagePathTextBox"));
            var opacitySlider = Assert.IsType<Slider>(sut.FindName("TabBackgroundOpacitySlider"));
            var blurSlider = Assert.IsType<Slider>(sut.FindName("TabBackgroundBlurRadiusSlider"));
            var previewBorder = Assert.IsType<Border>(sut.FindName("TabBackgroundPreviewBorder"));

            // Assert: 初期状態（デフォルト（なし））
            Assert.True(targetComboBox.Items.Count >= 11);
            Assert.Equal(3, typeComboBox.Items.Count);
            Assert.False(imagePathTextBox.IsEnabled);
            Assert.False(opacitySlider.IsEnabled);
            Assert.False(blurSlider.IsEnabled);
            Assert.NotNull(previewBorder);

            // Act: カスタム画像へ切替
            typeComboBox.SelectedItem = "カスタム画像";
            rootContent.UpdateLayout();

            // Assert: 画像欄・スライダーが有効化されること
            Assert.True(imagePathTextBox.IsEnabled);
            Assert.True(opacitySlider.IsEnabled);
            Assert.True(blurSlider.IsEnabled);
            Assert.Equal(TabBackgroundType.CustomImage, persistedUiSettings.DefaultTabBackground.BackgroundType);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 外観・背景カテゴリで有効なカスタム画像が読み込まれた際、プレースホルダ案内 TextBlock が Collapsed になり
    /// エラー文言が重なって表示されないこと、および画像クリア時に再び Visible へ戻ることを検証します。
    /// </summary>
    [Fact]
    public void 外観背景カテゴリ_有効画像表示時_プレースホルダテキストがCollapsedとなりエラー文言が表示されないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string tempImagePath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ae_dialog_bg_{Guid.NewGuid():N}.png");
            System.IO.File.WriteAllBytes(
                tempImagePath,
                Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));

            try
            {
                using var listener = new BindingErrorTraceListener();
                var storedUiSettings = new UiSettings
                {
                    DefaultTabBackground = new TabBackgroundConfig
                    {
                        BackgroundType = TabBackgroundType.CustomImage,
                        ImagePath = tempImagePath,
                        Opacity = 0.5,
                        BlurRadius = 0.0
                    }
                };
                var settingsServiceMock = new Mock<ISettingsService>();
                settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
                var uiSettingsServiceMock = new Mock<IUiSettingsService>();
                uiSettingsServiceMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
                uiSettingsServiceMock
                    .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
                    .Callback<Action<UiSettings>>(update => update(storedUiSettings));
                var audioServiceMock = new Mock<IAudioService>();
                var vm = new SettingsViewModel(settingsServiceMock.Object, audioServiceMock.Object, uiSettingsService: uiSettingsServiceMock.Object);
                vm.SelectedCategory = "外観・背景";

                var sut = new SettingsDialog(vm);
                var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
                rootContent.Measure(new Size(760, 560));
                rootContent.Arrange(new Rect(0, 0, 760, 560));
                rootContent.UpdateLayout();

                var placeholderTextBlock = Assert.IsType<TextBlock>(sut.FindName("TabBackgroundPreviewPlaceholderTextBlock"));

                // Assert 1: 有効なプレビュー画像表示中はプレースホルダが非表示かつ空文字であること
                Assert.True(vm.HasTabBackgroundPreviewImage);
                Assert.Equal(Visibility.Collapsed, placeholderTextBlock.Visibility);
                Assert.Equal(string.Empty, placeholderTextBlock.Text);

                // Act 2: 画像をクリアして未選択状態へ戻す
                vm.ClearTabBackgroundImageCommand.Execute(null);
                rootContent.UpdateLayout();

                // Assert 2: プレースホルダが再表示され未選択案内が表示されること
                Assert.False(vm.HasTabBackgroundPreviewImage);
                Assert.Equal(Visibility.Visible, placeholderTextBlock.Visibility);
                Assert.Contains("画像ファイルを選択", placeholderTextBlock.Text);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                if (System.IO.File.Exists(tempImagePath))
                {
                    System.IO.File.Delete(tempImagePath);
                }
            }
        });
    }

    /// <summary>
    /// エフェクト・再生カテゴリに「歌詞作成（LRC 自動生成）設定」のデフォルトオフセット操作 UI が配置されており、
    /// 微調整・リセット操作で表示が即時更新されバインディングエラーが発生しないことを検証します。
    /// </summary>
    [Fact]
    public void エフェクト再生カテゴリ_LRCデフォルトオフセット設定UI操作時_表示更新とリセットおよびバインディングエラーがないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var storedSettings = new AppSettings();
            var settingsServiceMock = new Mock<ISettingsService>();
            settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);
            settingsServiceMock
                .Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
                .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => storedSettings = update(storedSettings))
                .Returns(Task.CompletedTask);
            var audioServiceMock = new Mock<IAudioService>();
            var vm = new SettingsViewModel(settingsServiceMock.Object, audioServiceMock.Object);
            vm.SelectedCategory = "エフェクト・再生";

            var sut = new SettingsDialog(vm);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 560));
            rootContent.Arrange(new Rect(0, 0, 760, 560));
            rootContent.UpdateLayout();

            var displayText = Assert.IsType<TextBlock>(sut.FindName("LrcDefaultOffsetDisplayTextBlock"));
            var minusHalfButton = Assert.IsType<Button>(sut.FindName("LrcDefaultOffsetMinusHalfButton"));
            var minusTenthButton = Assert.IsType<Button>(sut.FindName("LrcDefaultOffsetMinusTenthButton"));
            var plusTenthButton = Assert.IsType<Button>(sut.FindName("LrcDefaultOffsetPlusTenthButton"));
            var plusHalfButton = Assert.IsType<Button>(sut.FindName("LrcDefaultOffsetPlusHalfButton"));
            var resetButton = Assert.IsType<Button>(sut.FindName("ResetLrcDefaultOffsetButton"));
            var noteText = Assert.IsType<TextBlock>(sut.FindName("LrcDefaultOffsetNoteTextBlock"));

            Assert.Equal("+0.0s", displayText.Text);
            Assert.NotNull(minusTenthButton);
            Assert.NotNull(plusHalfButton);
            Assert.Contains("LRC 自動生成", noteText.Text);

            // Act: -0.5s → +0.1s → リセット
            minusHalfButton.Command.Execute(minusHalfButton.CommandParameter);
            plusTenthButton.Command.Execute(plusTenthButton.CommandParameter);
            rootContent.UpdateLayout();

            // Assert 1: 表示および永続化が更新されること
            Assert.Equal("-0.4s", displayText.Text);
            Assert.Equal(-0.4, storedSettings.LrcGeneration.DefaultOffsetSeconds);
            Assert.True(resetButton.Command.CanExecute(null));

            // Act 2: リセット
            resetButton.Command.Execute(null);
            rootContent.UpdateLayout();

            // Assert 2: 0.0s に戻りバインディングエラーがないこと
            Assert.Equal("+0.0s", displayText.Text);
            Assert.Equal(0.0, storedSettings.LrcGeneration.DefaultOffsetSeconds);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 外観・背景カテゴリのプレビュー枠において、リアルタイム BlurEffect が使用されず
    /// 事前ブラー済み単一 Image と BitmapCache で構成されていること、およびぼかし半径変更時にプレビュー画像が更新されることを検証します。
    /// </summary>
    [Fact]
    public void 外観背景カテゴリ_プレビュー枠定義およびぼかし半径変更時_リアルタイムBlurEffect非使用かつ事前ブラー画像へ更新されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string tempImagePath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ae_dialog_blur_{Guid.NewGuid():N}.png");
            System.IO.File.WriteAllBytes(
                tempImagePath,
                Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));

            try
            {
                using var listener = new BindingErrorTraceListener();
                var storedUiSettings = new UiSettings
                {
                    DefaultTabBackground = new TabBackgroundConfig
                    {
                        BackgroundType = TabBackgroundType.CustomImage,
                        ImagePath = tempImagePath,
                        Opacity = 0.6,
                        BlurRadius = 0.0
                    }
                };
                var settingsServiceMock = new Mock<ISettingsService>();
                settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
                var uiSettingsServiceMock = new Mock<IUiSettingsService>();
                uiSettingsServiceMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
                uiSettingsServiceMock
                    .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
                    .Callback<Action<UiSettings>>(update => update(storedUiSettings));
                var audioServiceMock = new Mock<IAudioService>();
                var vm = new SettingsViewModel(settingsServiceMock.Object, audioServiceMock.Object, uiSettingsService: uiSettingsServiceMock.Object);
                vm.SelectedCategory = "外観・背景";

                var sut = new SettingsDialog(vm);
                var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
                rootContent.Measure(new Size(760, 560));
                rootContent.Arrange(new Rect(0, 0, 760, 560));
                rootContent.UpdateLayout();

                var previewBorder = Assert.IsType<Border>(sut.FindName("TabBackgroundPreviewBorder"));
                var previewGrid = Assert.IsType<Grid>(previewBorder.Child);
                var previewImage = Assert.IsType<Image>(sut.FindName("TabBackgroundPreviewImage"));
                var legacyBlurredImage = sut.FindName("TabBackgroundPreviewBlurredImage");
                var initialSource = vm.TabBackgroundPreviewImageSource;

                // Act: ぼかし半径を 20px へ変更
                vm.SelectedTabBackgroundBlurRadius = 20.0;
                rootContent.UpdateLayout();

                // Assert: リアルタイム BlurEffect なし・BitmapCache 設定・事前ブラー画像へ更新・バインディングエラー 0 件
                Assert.Null(legacyBlurredImage);
                Assert.Null(previewImage.Effect);
                Assert.IsType<System.Windows.Media.BitmapCache>(previewGrid.CacheMode);
                Assert.NotNull(initialSource);
                Assert.NotNull(vm.TabBackgroundPreviewImageSource);
                Assert.True(vm.TabBackgroundPreviewImageSource!.IsFrozen);
                Assert.NotSame(initialSource, vm.TabBackgroundPreviewImageSource);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                if (System.IO.File.Exists(tempImagePath))
                {
                    System.IO.File.Delete(tempImagePath);
                }
            }
        });
    }

    /// <summary>
    /// 「エフェクト・再生」カテゴリ選択時にシャッフル再生設定の各コントロールが生成され、バインディングエラーなしで表示されることを検証します。
    /// </summary>
    [Fact]
    public void エフェクト再生カテゴリ_シャッフル再生設定コントロールが生成されバインディングエラーが発生しないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var storedSettings = AppSettings.Default.WithPlayback(p => p.WithShuffleSettings(new ShuffleSettings
            {
                Mode = ShuffleMode.Probabilistic,
                ArtistAffinity = -0.6,
                AlbumAffinity = 0.3,
                YearAffinity = 0.8,
                PlayCountBalance = -0.4,
            }));
            var settingsServiceMock = new Mock<ISettingsService>();
            settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);
            settingsServiceMock
                .Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
                .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => storedSettings = update(storedSettings))
                .Returns(Task.CompletedTask);
            var audioServiceMock = new Mock<IAudioService>();
            var vm = new SettingsViewModel(settingsServiceMock.Object, audioServiceMock.Object);
            vm.SelectedCategory = "エフェクト・再生";

            // Act
            var sut = new SettingsDialog(vm);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 560));
            rootContent.Arrange(new Rect(0, 0, 760, 560));
            rootContent.UpdateLayout();

            var modeComboBox = Assert.IsType<ComboBox>(sut.FindName("ShuffleModeComboBox"));
            var modeDescription = Assert.IsType<TextBlock>(sut.FindName("ShuffleModeDescriptionTextBlock"));
            var artistSlider = Assert.IsType<Slider>(sut.FindName("ShuffleArtistAffinitySlider"));
            var albumSlider = Assert.IsType<Slider>(sut.FindName("ShuffleAlbumAffinitySlider"));
            var yearSlider = Assert.IsType<Slider>(sut.FindName("ShuffleYearAffinitySlider"));
            var playCountSlider = Assert.IsType<Slider>(sut.FindName("ShufflePlayCountBalanceSlider"));
            var resetButton = Assert.IsType<Button>(sut.FindName("ResetShuffleSettingsButton"));

            // Assert
            Assert.Equal(ShuffleMode.Probabilistic, modeComboBox.SelectedValue);
            Assert.Contains("確率抽選", modeDescription.Text);
            Assert.Equal(-0.6, artistSlider.Value);
            Assert.Equal(0.3, albumSlider.Value);
            Assert.Equal(0.8, yearSlider.Value);
            Assert.Equal(-0.4, playCountSlider.Value);
            Assert.NotNull(resetButton.Command);
            Assert.True(resetButton.Command.CanExecute(null));
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 「オーディオデバイス」カテゴリで WASAPI 排他＋DoP 選択時に、音量（DAC 側調整）およびスペクトラムアナライザー OFF の案内テキストが表示されバインディングエラーが発生しないことを検証します。
    /// </summary>
    [Fact]
    public void オーディオデバイスカテゴリ_WASAPI排他DoP選択時_音量DAC調整とスペクトラムアナライザーOFFの案内が表示されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var storedSettings = AppSettings.Default.WithPlayback(p => p
                .WithAudioOutputMode(AudioOutputMode.WasapiExclusive)
                .WithDsdOutputMode(DsdOutputMode.DoP));
            var settingsServiceMock = new Mock<ISettingsService>();
            settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);
            var audioServiceMock = new Mock<IAudioService>();
            var vm = new SettingsViewModel(settingsServiceMock.Object, audioServiceMock.Object);
            vm.SelectedCategory = "オーディオデバイス";

            // Act
            var sut = new SettingsDialog(vm);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 560));
            rootContent.Arrange(new Rect(0, 0, 760, 560));
            rootContent.UpdateLayout();

            var noticeTextBlock = Assert.IsType<TextBlock>(sut.FindName("OutputModeNoticeTextBlock"));

            // Assert
            Assert.Contains("DoP", noticeTextBlock.Text);
            Assert.Contains("DAC", noticeTextBlock.Text);
            Assert.Contains("音量", noticeTextBlock.Text);
            Assert.Contains("スペクトラムアナライザー", noticeTextBlock.Text);
            Assert.Contains("OFF", noticeTextBlock.Text);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 「ショートカット」カテゴリにグローバルショートカット設定の CheckBox・補足説明・警告表示が配置され、バインディングエラーが発生しないことを検証します
    /// </summary>
    [Fact]
    public void ショートカットカテゴリ_グローバルショートカットCheckBoxと補足説明が正しくバインドされること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var settingsServiceMock = new Mock<ISettingsService>();
            settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default);
            var audioServiceMock = new Mock<IAudioService>();
            var uiSettingsService = new InMemoryUiSettingsService(new UiSettings { EnableGlobalShortcuts = false });
            var vm = new SettingsViewModel(
                settingsServiceMock.Object,
                audioServiceMock.Object,
                uiSettingsService: uiSettingsService);
            vm.SelectedCategory = "ショートカット";

            // Act
            var sut = new SettingsDialog(vm);
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
            rootContent.Measure(new Size(760, 560));
            rootContent.Arrange(new Rect(0, 0, 760, 560));
            rootContent.UpdateLayout();

            var checkBox = Assert.IsType<CheckBox>(sut.FindName("EnableGlobalShortcutsCheckBox"));
            var noteTextBlock = Assert.IsType<TextBlock>(sut.FindName("GlobalShortcutsNoteTextBlock"));
            var warningTextBlock = Assert.IsType<TextBlock>(sut.FindName("GlobalShortcutWarningTextBlock"));

            Assert.False(checkBox.IsChecked);
            checkBox.IsChecked = true;

            // Assert
            Assert.True(vm.EnableGlobalShortcuts);
            Assert.True(uiSettingsService.LoadSettings().EnableGlobalShortcuts);
            Assert.Contains("修飾キー", noteTextBlock.Text);
            Assert.Equal(Visibility.Collapsed, warningTextBlock.Visibility);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 統計リセット結果のダイアログ内フィードバック領域が固定高さ・初期 Hidden で配置され、
    /// 成功・失敗の切替時も閉じるボタンの位置がずれないこと、およびバインディングエラー 0 件であることを検証します。
    /// </summary>
    [Fact]
    public void フッター領域_統計リセットフィードバック表示切替時_ボタン位置がずれず成功失敗が視認できること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange: 成功ケース（バインディングエラー検証は意図的 TraceWarning を発する失敗呼出の外側で実施）
            var settingsServiceMock = new Mock<ISettingsService>();
            settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default);
            var audioServiceMock = new Mock<IAudioService>();
            var statsRepo = new AudioEffector.Tests.TestDoubles.InMemoryListeningStatsRepository();
            using var statsService = new ListeningStatsApplicationService(statsRepo, audioServiceMock.Object);
            var dialogService = new FakeDialogService { ConfirmationResult = true };
            using var toastService = new FakeToastService();
            var vm = new SettingsViewModel(
                settingsServiceMock.Object,
                audioServiceMock.Object,
                listeningStatsService: statsService,
                dialogService: dialogService,
                toastService: toastService);
            vm.SelectedCategory = "データ管理・その他";

            using (var listener = new BindingErrorTraceListener())
            {
                var sut = new SettingsDialog(vm);
                var root = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);
                root.Measure(new Size(760, 560));
                root.Arrange(new Rect(0, 0, 760, 560));
                root.UpdateLayout();

                var statusBorder = Assert.IsType<Border>(sut.FindName("ResetListeningStatsStatusBorder"));
                var statusIcon = Assert.IsType<TextBlock>(sut.FindName("ResetListeningStatsStatusIcon"));
                var statusText = Assert.IsType<TextBlock>(sut.FindName("ResetListeningStatsStatusTextBlock"));
                var closeButton = Assert.IsType<Button>(sut.FindName("CloseButton"));

                // Assert initial state (Hidden & fixed height)
                Assert.Equal(30d, statusBorder.Height);
                Assert.Equal(Visibility.Hidden, statusBorder.Visibility);
                Point closePosBefore = closeButton.TranslatePoint(new Point(0, 0), root);

                // Act: 統計リセット成功
                vm.ResetListeningStatsCommand.Execute(null);
                root.Measure(new Size(760, 560));
                root.Arrange(new Rect(0, 0, 760, 560));
                root.UpdateLayout();

                // Assert success state & zero layout shift
                Point closePosAfterSuccess = closeButton.TranslatePoint(new Point(0, 0), root);
                Assert.Equal(Visibility.Visible, statusBorder.Visibility);
                Assert.Equal("✓", statusIcon.Text);
                Assert.Contains("リセットしました", statusText.Text);
                Assert.Equal(closePosBefore, closePosAfterSuccess);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }

            // Arrange & Act: 統計リセット失敗（失敗時の意図的 Trace.TraceWarning が BindingErrorTraceListener に誤検知されないよう分離）
            var failingRepoMock = new Mock<IListeningStatsRepository>();
            failingRepoMock.Setup(r => r.ClearAllAsync(It.IsAny<CancellationToken>()))
                .ThrowsAsync(new System.IO.IOException("Disk full"));
            using var failingStatsService = new ListeningStatsApplicationService(failingRepoMock.Object, audioServiceMock.Object);
            var failingVm = new SettingsViewModel(
                settingsServiceMock.Object,
                audioServiceMock.Object,
                listeningStatsService: failingStatsService,
                dialogService: dialogService,
                toastService: toastService);
            failingVm.SelectedCategory = "データ管理・その他";

            var failingDialog = new SettingsDialog(failingVm);
            var failingRoot = Assert.IsAssignableFrom<FrameworkElement>(failingDialog.Content);
            failingRoot.Measure(new Size(760, 560));
            failingRoot.Arrange(new Rect(0, 0, 760, 560));
            failingRoot.UpdateLayout();

            var failingCloseButton = Assert.IsType<Button>(failingDialog.FindName("CloseButton"));
            Point failingCloseBefore = failingCloseButton.TranslatePoint(new Point(0, 0), failingRoot);

            failingVm.ResetListeningStatsCommand.Execute(null);
            failingRoot.Measure(new Size(760, 560));
            failingRoot.Arrange(new Rect(0, 0, 760, 560));
            failingRoot.UpdateLayout();

            var failingBorder = Assert.IsType<Border>(failingDialog.FindName("ResetListeningStatsStatusBorder"));
            var failingIcon = Assert.IsType<TextBlock>(failingDialog.FindName("ResetListeningStatsStatusIcon"));
            var failingText = Assert.IsType<TextBlock>(failingDialog.FindName("ResetListeningStatsStatusTextBlock"));
            Point failingCloseAfter = failingCloseButton.TranslatePoint(new Point(0, 0), failingRoot);

            // Assert failure state & zero layout shift
            Assert.Equal(Visibility.Visible, failingBorder.Visibility);
            Assert.Equal("×", failingIcon.Text);
            Assert.Contains("リセットに失敗しました", failingText.Text);
            Assert.Equal(failingCloseBefore, failingCloseAfter);
        });
    }
}
