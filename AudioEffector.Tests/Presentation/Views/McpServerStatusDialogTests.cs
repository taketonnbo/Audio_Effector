using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AudioEffector.Application.Settings;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="McpServerStatusDialog"/> の稼働中／停止中表示、IPC パイプ名未接続フォールバック、
/// コピー操作・最新状態更新・閉じる操作、およびダーク／ライト両テーマ描画整合を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class McpServerStatusDialogTests
{
    /// <summary>
    /// MCP サーバー稼働中のスナップショット指定時、稼働ステータスバッジ・IPC パイプ名・コピーボタン活性・
    /// 既定起動モード・データ保存先が正しく表示され、バインディングエラーが 0 件であることを検証します。
    /// </summary>
    [Fact]
    public void 表示内容_MCPサーバー稼働中指定時_ステータスバッジとパイプ名と連携設定が正しく表示されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var snapshot = new McpServerStatusSnapshot(
                IsRunning: true,
                PipeName: "AudioEffector.McpIpc.12345",
                DefaultLaunchMode: McpLaunchMode.MiniPlayer,
                DataDirectoryPath: @"C:\Users\Test\AppData\Roaming\AudioEffector");

            var sut = new McpServerStatusDialog(
                snapshot,
                refreshSnapshotProvider: null,
                toastService: null,
                clipboardWriter: null);

            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);

            // Act
            rootContent.Measure(new Size(520, 600));
            rootContent.Arrange(new Rect(0, 0, 520, 600));
            rootContent.UpdateLayout();

            var statusBadgeText = Assert.IsType<TextBlock>(sut.FindName("StatusBadgeTextBlock"));
            var statusDetailText = Assert.IsType<TextBlock>(sut.FindName("StatusDetailTextBlock"));
            var pipeNameBox = Assert.IsType<TextBox>(sut.FindName("PipeNameTextBox"));
            var copyButton = Assert.IsType<Button>(sut.FindName("CopyPipeNameButton"));
            var launchModeValue = Assert.IsType<TextBlock>(sut.FindName("LaunchModeValueTextBlock"));
            var dataDirectoryBox = Assert.IsType<TextBox>(sut.FindName("DataDirectoryTextBox"));

            // Assert
            Assert.Equal("MCP サーバー状態", sut.Title);
            Assert.Equal(WindowStartupLocation.CenterOwner, sut.WindowStartupLocation);
            Assert.Equal(McpServerStatusDialog.RunningStatusLabel, statusBadgeText.Text);
            Assert.Equal(McpServerStatusDialog.RunningStatusLabel, statusDetailText.Text);
            Assert.Equal("AudioEffector.McpIpc.12345", pipeNameBox.Text);
            Assert.True(pipeNameBox.IsReadOnly);
            Assert.True(copyButton.IsEnabled);
            Assert.Equal("ミニプレイヤー", launchModeValue.Text);
            Assert.Equal(@"C:\Users\Test\AppData\Roaming\AudioEffector", dataDirectoryBox.Text);
            Assert.True(dataDirectoryBox.IsReadOnly);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// MCP サーバー停止中かつ IPC パイプ名・データ保存先が未設定の場合、
    /// 停止中ステータスとフォールバック表記が表示され、コピーボタンが非活性になることを検証します。
    /// </summary>
    [Fact]
    public void 表示内容_停止中および未接続時_フォールバック表記とコピーボタン非活性になること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var snapshot = new McpServerStatusSnapshot(
                IsRunning: false,
                PipeName: "   ",
                DefaultLaunchMode: McpLaunchMode.Normal,
                DataDirectoryPath: "");

            // Act
            var sut = new McpServerStatusDialog(
                snapshot,
                refreshSnapshotProvider: null,
                toastService: null,
                clipboardWriter: null);

            var statusBadgeText = Assert.IsType<TextBlock>(sut.FindName("StatusBadgeTextBlock"));
            var statusDetailText = Assert.IsType<TextBlock>(sut.FindName("StatusDetailTextBlock"));
            var pipeNameBox = Assert.IsType<TextBox>(sut.FindName("PipeNameTextBox"));
            var copyButton = Assert.IsType<Button>(sut.FindName("CopyPipeNameButton"));
            var launchModeValue = Assert.IsType<TextBlock>(sut.FindName("LaunchModeValueTextBlock"));
            var dataDirectoryBox = Assert.IsType<TextBox>(sut.FindName("DataDirectoryTextBox"));

            // Assert
            Assert.Equal(McpServerStatusDialog.StoppedStatusLabel, statusBadgeText.Text);
            Assert.Equal(McpServerStatusDialog.StoppedStatusLabel, statusDetailText.Text);
            Assert.Equal(McpServerStatusDialog.DisconnectedPipeFallback, pipeNameBox.Text);
            Assert.False(copyButton.IsEnabled);
            Assert.Equal("通常ウィンドウ", launchModeValue.Text);
            Assert.Equal(McpServerStatusDialog.EmptyFallback, dataDirectoryBox.Text);
        });
    }

    /// <summary>
    /// FormatLaunchMode が McpLaunchMode の各値に対して期待される日本語ラベルを返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData(McpLaunchMode.MiniPlayer, "ミニプレイヤー")]
    [InlineData(McpLaunchMode.Normal, "通常ウィンドウ")]
    public void FormatLaunchMode_各起動モード指定時_対応する日本語ラベルを返すこと(McpLaunchMode mode, string expected)
    {
        // Arrange / Act
        string actual = McpServerStatusDialog.FormatLaunchMode(mode);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// IPC パイプ名の「コピー」ボタン押下時、クリップボードへパイプ名が書き込まれ、
    /// インラインフィードバック表示と IToastService.ShowSuccess 呼び出しが行われることを検証します。
    /// </summary>
    [Fact]
    public void パイプ名コピー_成功時_クリップボード書込とインラインおよびトースト通知が行われること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var toastService = new FakeToastService();
            string? copiedText = null;
            var snapshot = new McpServerStatusSnapshot(
                IsRunning: true,
                PipeName: "AudioEffector.McpIpc.CopyTest",
                DefaultLaunchMode: McpLaunchMode.MiniPlayer,
                DataDirectoryPath: @"C:\Data");

            var sut = new McpServerStatusDialog(
                snapshot,
                refreshSnapshotProvider: null,
                toastService: toastService,
                clipboardWriter: text =>
                {
                    copiedText = text;
                    return true;
                });

            var copyButton = Assert.IsType<Button>(sut.FindName("CopyPipeNameButton"));
            var feedbackText = Assert.IsType<TextBlock>(sut.FindName("ActionFeedbackTextBlock"));

            // Act
            copyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert
            Assert.Equal("AudioEffector.McpIpc.CopyTest", copiedText);
            Assert.Equal(Visibility.Visible, feedbackText.Visibility);
            Assert.Contains("コピーしました", feedbackText.Text, StringComparison.Ordinal);
            var toastCall = Assert.Single(toastService.Calls);
            Assert.Equal(ToastType.Success, toastCall.Type);
            Assert.Contains("コピーしました", toastCall.Message, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// IPC パイプ名のコピー時にクリップボード書き込みが失敗した場合、
    /// 例外を送出せずエラーフィードバックと IToastService.ShowError が発行されることを検証します。
    /// </summary>
    [Fact]
    public void パイプ名コピー_失敗時_例外を送出せずエラーフィードバックとエラートーストを発行すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var toastService = new FakeToastService();
            var snapshot = new McpServerStatusSnapshot(
                IsRunning: true,
                PipeName: "AudioEffector.McpIpc.FailTest",
                DefaultLaunchMode: McpLaunchMode.MiniPlayer,
                DataDirectoryPath: @"C:\Data");

            var sut = new McpServerStatusDialog(
                snapshot,
                refreshSnapshotProvider: null,
                toastService: toastService,
                clipboardWriter: _ => false);

            var copyButton = Assert.IsType<Button>(sut.FindName("CopyPipeNameButton"));
            var feedbackText = Assert.IsType<TextBlock>(sut.FindName("ActionFeedbackTextBlock"));

            // Act
            copyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert
            Assert.Equal(Visibility.Visible, feedbackText.Visibility);
            Assert.Contains("失敗しました", feedbackText.Text, StringComparison.Ordinal);
            var toastCall = Assert.Single(toastService.Calls);
            Assert.Equal(ToastType.Error, toastCall.Type);
        });
    }

    /// <summary>
    /// 「最新の状態に更新」ボタン押下時、プロバイダが再評価されて停止中から稼働中への遷移および
    /// パイプ名・コピーボタン活性・連携設定・フィードバックが即時更新されることを検証します。
    /// </summary>
    [Fact]
    public void 最新の状態に更新_停止中から稼働中へ変化時_表示内容とコピーボタン活性が即時更新されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            int refreshCount = 0;
            var initialSnapshot = new McpServerStatusSnapshot(
                IsRunning: false,
                PipeName: null,
                DefaultLaunchMode: McpLaunchMode.MiniPlayer,
                DataDirectoryPath: @"C:\OldData");
            var updatedSnapshot = new McpServerStatusSnapshot(
                IsRunning: true,
                PipeName: "AudioEffector.McpIpc.Refreshed",
                DefaultLaunchMode: McpLaunchMode.Normal,
                DataDirectoryPath: @"D:\NewData");

            var sut = new McpServerStatusDialog(
                initialSnapshot,
                refreshSnapshotProvider: () =>
                {
                    refreshCount++;
                    return updatedSnapshot;
                },
                toastService: null,
                clipboardWriter: null);

            var refreshButton = Assert.IsType<Button>(sut.FindName("RefreshStatusButton"));
            var statusBadgeText = Assert.IsType<TextBlock>(sut.FindName("StatusBadgeTextBlock"));
            var pipeNameBox = Assert.IsType<TextBox>(sut.FindName("PipeNameTextBox"));
            var copyButton = Assert.IsType<Button>(sut.FindName("CopyPipeNameButton"));
            var launchModeValue = Assert.IsType<TextBlock>(sut.FindName("LaunchModeValueTextBlock"));
            var dataDirectoryBox = Assert.IsType<TextBox>(sut.FindName("DataDirectoryTextBox"));
            var feedbackText = Assert.IsType<TextBlock>(sut.FindName("ActionFeedbackTextBlock"));

            Assert.Equal(McpServerStatusDialog.StoppedStatusLabel, statusBadgeText.Text);
            Assert.False(copyButton.IsEnabled);

            // Act
            refreshButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert
            Assert.Equal(1, refreshCount);
            Assert.Equal(updatedSnapshot, sut.CurrentSnapshot);
            Assert.Equal(McpServerStatusDialog.RunningStatusLabel, statusBadgeText.Text);
            Assert.Equal("AudioEffector.McpIpc.Refreshed", pipeNameBox.Text);
            Assert.True(copyButton.IsEnabled);
            Assert.Equal("通常ウィンドウ", launchModeValue.Text);
            Assert.Equal(@"D:\NewData", dataDirectoryBox.Text);
            Assert.Equal(Visibility.Visible, feedbackText.Visibility);
            Assert.Contains("最新の状態に更新しました", feedbackText.Text, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// 「閉じる」ボタンが既定・キャンセル（Esc）ボタンとして構成されており、クリックで例外なく閉じられることを検証します。
    /// </summary>
    [Fact]
    public void 閉じるボタン_既定およびEscキャンセル設定済みでクリック可能であること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var snapshot = new McpServerStatusSnapshot(
                IsRunning: true,
                PipeName: "AudioEffector.McpIpc.CloseTest",
                DefaultLaunchMode: McpLaunchMode.MiniPlayer,
                DataDirectoryPath: @"C:\Data");
            var sut = new McpServerStatusDialog(snapshot);
            var closeButton = Assert.IsType<Button>(sut.FindName("CloseButton"));

            // Act
            closeButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert
            Assert.Equal("閉じる", closeButton.Content);
            Assert.True(closeButton.IsDefault);
            Assert.True(closeButton.IsCancel);
        });
    }

    /// <summary>
    /// ダーク・ライト両テーマのリソース辞書適用状態でレイアウト計測してもバインディングエラーが発生せず、
    /// ウィンドウ背景およびボタン・入力欄へテーマブラシが正しく適用されることを検証します。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void テーマ適用_ダークおよびライトテーマ描画時_バインディングエラー0件でテーマブラシが適用されること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            var snapshot = new McpServerStatusSnapshot(
                IsRunning: true,
                PipeName: "AudioEffector.McpIpc.ThemeTest",
                DefaultLaunchMode: McpLaunchMode.MiniPlayer,
                DataDirectoryPath: @"C:\Users\Test\AppData\Roaming\AudioEffector");

            var sut = new McpServerStatusDialog(snapshot);
            sut.Resources.MergedDictionaries.Add(themeDict);
            sut.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml"));
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);

            // Act
            rootContent.Measure(new Size(520, 600));
            rootContent.Arrange(new Rect(0, 0, 520, 600));
            rootContent.UpdateLayout();

            var closeButton = Assert.IsType<Button>(sut.FindName("CloseButton"));
            var refreshButton = Assert.IsType<Button>(sut.FindName("RefreshStatusButton"));
            var copyButton = Assert.IsType<Button>(sut.FindName("CopyPipeNameButton"));
            var pipeNameBox = Assert.IsType<TextBox>(sut.FindName("PipeNameTextBox"));
            var dataDirectoryBox = Assert.IsType<TextBox>(sut.FindName("DataDirectoryTextBox"));

            // Assert
            Assert.Same(themeDict["WindowBackgroundBrush"], sut.Background);
            Assert.Same(themeDict["NeonCyanBrush"], closeButton.Background);
            Assert.Same(themeDict["InverseTextForegroundBrush"], closeButton.Foreground);
            Assert.Same(themeDict["ControlBackgroundBrush"], refreshButton.Background);
            Assert.Same(themeDict["TextForegroundBrush"], refreshButton.Foreground);
            Assert.Same(themeDict["ControlBackgroundBrush"], copyButton.Background);
            Assert.Same(themeDict["ControlBackgroundBrush"], pipeNameBox.Background);
            Assert.Same(themeDict["ControlBackgroundBrush"], dataDirectoryBox.Background);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }
}
