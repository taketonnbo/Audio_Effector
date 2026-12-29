using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using AudioEffector.Application.Settings;
using AudioEffector.Presentation.Services;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// MCP サーバー（Named Pipe IPC）の稼働状態・IPC パイプ名・連携設定サマリをテーマ準拠で表示し、
/// パイプ名・データ保存先のコピーおよび最新状態の再取得を提供する専用ダイアログ
/// </summary>
public partial class McpServerStatusDialog : Window
{
    /// <summary>稼働中ステータス表示ラベル</summary>
    internal const string RunningStatusLabel = "稼働中（Named Pipe IPC 待受中）";

    /// <summary>停止中ステータス表示ラベル</summary>
    internal const string StoppedStatusLabel = "停止中";

    /// <summary>IPC パイプ未接続時のフォールバック表示ラベル</summary>
    internal const string DisconnectedPipeFallback = "未接続";

    /// <summary>未設定項目用のフォールバック表示ラベル</summary>
    internal const string EmptyFallback = "-";

    private static readonly SolidColorBrush StoppedStatusBrush = CreateFrozenBrush(0xD6, 0x9E, 0x2E);
    private static readonly SolidColorBrush ErrorFeedbackBrush = CreateFrozenBrush(0xE5, 0x3E, 0x3E);

    private readonly Func<McpServerStatusSnapshot>? _refreshSnapshotProvider;
    private readonly IToastService? _toastService;
    private readonly Func<string, bool>? _clipboardWriter;
    private string _currentPipeName = string.Empty;
    private string _currentDataDirectory = string.Empty;

    /// <summary>
    /// 現在ダイアログに表示している MCP サーバースナップショットを取得します
    /// </summary>
    public McpServerStatusSnapshot CurrentSnapshot { get; private set; }

    /// <summary>
    /// 指定されたスナップショットおよび任意の再取得プロバイダ・トーストサービスでダイアログを初期化します
    /// </summary>
    /// <param name="initialSnapshot">初期表示する MCP サーバー状態スナップショット</param>
    /// <param name="refreshSnapshotProvider">「最新の状態に更新」押下時に最新状態を取得するデリゲート（任意）</param>
    /// <param name="toastService">コピー完了などのフィードバック用トースト通知サービス（任意）</param>
    public McpServerStatusDialog(
        McpServerStatusSnapshot initialSnapshot,
        Func<McpServerStatusSnapshot>? refreshSnapshotProvider = null,
        IToastService? toastService = null)
        : this(
            initialSnapshot,
            refreshSnapshotProvider,
            toastService,
            clipboardWriter: null)
    {
    }

    /// <summary>
    /// 単体テスト用にクリップボード書き込み処理を差し替えてダイアログを初期化します
    /// </summary>
    /// <param name="initialSnapshot">初期表示する MCP サーバー状態スナップショット</param>
    /// <param name="refreshSnapshotProvider">最新状態再取得デリゲート（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="clipboardWriter">クリップボード書き込みデリゲート（省略時は <see cref="Clipboard.SetText(string)"/>）</param>
    internal McpServerStatusDialog(
        McpServerStatusSnapshot initialSnapshot,
        Func<McpServerStatusSnapshot>? refreshSnapshotProvider,
        IToastService? toastService,
        Func<string, bool>? clipboardWriter)
    {
        CurrentSnapshot = initialSnapshot ?? throw new ArgumentNullException(nameof(initialSnapshot));
        _refreshSnapshotProvider = refreshSnapshotProvider;
        _toastService = toastService;
        _clipboardWriter = clipboardWriter;

        InitializeComponent();
        WindowThemeHelper.EnableTitleBarTheme(this);

        ApplySnapshot(CurrentSnapshot);
        Loaded += McpServerStatusDialog_Loaded;
    }

    private void McpServerStatusDialog_Loaded(object sender, RoutedEventArgs e)
    {
        _ = CloseButton.Focus();
        Keyboard.Focus(CloseButton);
    }

    private void ApplySnapshot(McpServerStatusSnapshot snapshot)
    {
        CurrentSnapshot = snapshot;

        string statusText = snapshot.IsRunning ? RunningStatusLabel : StoppedStatusLabel;
        StatusBadgeTextBlock.Text = statusText;
        StatusDetailTextBlock.Text = statusText;

        if (snapshot.IsRunning)
        {
            AccentTopBar.SetResourceReference(Border.BackgroundProperty, "NeonCyanBrush");
            StatusBadgeBorder.SetResourceReference(Border.BorderBrushProperty, "NeonCyanBrush");
            StatusIndicatorDot.SetResourceReference(Shape.FillProperty, "NeonCyanBrush");
            StatusBadgeTextBlock.SetResourceReference(TextBlock.ForegroundProperty, "NeonCyanBrush");
        }
        else
        {
            AccentTopBar.Background = StoppedStatusBrush;
            StatusBadgeBorder.BorderBrush = StoppedStatusBrush;
            StatusIndicatorDot.Fill = StoppedStatusBrush;
            StatusBadgeTextBlock.Foreground = StoppedStatusBrush;
        }

        _currentPipeName = snapshot.PipeName?.Trim() ?? string.Empty;
        bool hasPipeName = !string.IsNullOrWhiteSpace(_currentPipeName);
        PipeNameTextBox.Text = hasPipeName ? _currentPipeName : DisconnectedPipeFallback;
        CopyPipeNameButton.IsEnabled = hasPipeName;
        CopyPipeNameButton.ToolTip = hasPipeName
            ? "IPC パイプ名をクリップボードにコピーします"
            : "IPC パイプが未接続のためコピーできません";

        LaunchModeValueTextBlock.Text = FormatLaunchMode(snapshot.DefaultLaunchMode);

        _currentDataDirectory = snapshot.DataDirectoryPath?.Trim() ?? string.Empty;
        bool hasDataDirectory = !string.IsNullOrWhiteSpace(_currentDataDirectory);
        DataDirectoryTextBox.Text = hasDataDirectory ? _currentDataDirectory : EmptyFallback;
        DataDirectoryTextBox.ToolTip = hasDataDirectory ? _currentDataDirectory : null;
        CopyDataDirectoryButton.IsEnabled = hasDataDirectory;
        CopyDataDirectoryButton.ToolTip = hasDataDirectory
            ? "データ保存先パスをクリップボードにコピーします"
            : "データ保存先が未設定のためコピーできません";
    }

    private void CopyPipeNameButton_Click(object sender, RoutedEventArgs e)
    {
        CopyToClipboardWithFeedback(_currentPipeName, "IPC パイプ名");
    }

    private void CopyDataDirectoryButton_Click(object sender, RoutedEventArgs e)
    {
        CopyToClipboardWithFeedback(_currentDataDirectory, "データ保存先");
    }

    private void CopyToClipboardWithFeedback(string value, string targetLabel)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        bool copied = TryCopyToClipboard(value);
        if (copied)
        {
            string message = $"{targetLabel}をクリップボードにコピーしました";
            ShowFeedback(message, isError: false);
            _toastService?.ShowSuccess(message);
        }
        else
        {
            string message = $"{targetLabel}のコピーに失敗しました";
            ShowFeedback(message, isError: true);
            _toastService?.ShowError(message);
        }
    }

    private void RefreshStatusButton_Click(object sender, RoutedEventArgs e)
    {
        McpServerStatusSnapshot latest = _refreshSnapshotProvider != null
            ? _refreshSnapshotProvider()
            : CurrentSnapshot;

        ApplySnapshot(latest);
        ShowFeedback("最新の状態に更新しました", isError: false);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        TryCloseDialog();
    }

    private void ShowFeedback(string message, bool isError)
    {
        ActionFeedbackTextBlock.Text = message;
        ActionFeedbackTextBlock.Visibility = Visibility.Visible;

        if (isError)
        {
            ActionFeedbackTextBlock.Foreground = ErrorFeedbackBrush;
        }
        else
        {
            ActionFeedbackTextBlock.SetResourceReference(TextBlock.ForegroundProperty, "NeonCyanBrush");
        }
    }

    private bool TryCopyToClipboard(string text)
    {
        if (_clipboardWriter != null)
        {
            return _clipboardWriter(text);
        }

        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private void TryCloseDialog()
    {
        if (ComponentDispatcher.IsThreadModal)
        {
            DialogResult = true;
        }
        else
        {
            Close();
        }
    }

    /// <summary>
    /// MCP 既定起動モードを表示用の日本語ラベルへ変換します
    /// </summary>
    /// <param name="mode">MCP 既定起動モード</param>
    /// <returns>表示用ラベル</returns>
    internal static string FormatLaunchMode(McpLaunchMode mode)
    {
        return mode switch
        {
            McpLaunchMode.Normal => "通常ウィンドウ",
            McpLaunchMode.MiniPlayer => "ミニプレイヤー",
            _ => "ミニプレイヤー"
        };
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// MCP サーバー状態確認ダイアログへ表示するスナップショット情報
/// </summary>
/// <param name="IsRunning">Named Pipe IPC サーバーが稼働中かどうか</param>
/// <param name="PipeName">IPC パイプ名（未接続時は <see langword="null"/> または空文字）</param>
/// <param name="DefaultLaunchMode">MCP ツール起動時の既定起動モード</param>
/// <param name="DataDirectoryPath">アプリのデータ保存先ディレクトリパス</param>
public sealed record McpServerStatusSnapshot(
    bool IsRunning,
    string? PipeName,
    McpLaunchMode DefaultLaunchMode,
    string? DataDirectoryPath);
