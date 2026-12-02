using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using AudioEffector.Presentation.Views;

namespace AudioEffector.Presentation.Services;

/// <summary>
/// <see cref="CommonMessageDialog"/> を用いてテーマ準拠の共通ダイアログを表示する <see cref="IDialogService"/> の WPF 実装
/// </summary>
public sealed class DialogService : IDialogService
{
    private readonly Func<Dispatcher?> _dispatcherProvider;
    private readonly Func<DialogRequest, DialogResultType> _dialogPresenter;

    /// <summary>
    /// 現在の WPF アプリケーションの <see cref="Dispatcher"/> とアクティブウィンドウ解決を用いるインスタンスを初期化します
    /// </summary>
    public DialogService()
        : this(
            () => System.Windows.Application.Current?.Dispatcher,
            PresentWithCommonMessageDialog)
    {
    }

    /// <summary>
    /// 任意の <see cref="Dispatcher"/> プロバイダとダイアログ表示デリゲートを指定してインスタンスを初期化します（単体テスト用）
    /// </summary>
    /// <param name="dispatcherProvider">ディスパッチャー取得デリゲート</param>
    /// <param name="dialogPresenter">ダイアログ表示および結果返却を行うデリゲート</param>
    internal DialogService(
        Func<Dispatcher?> dispatcherProvider,
        Func<DialogRequest, DialogResultType> dialogPresenter)
    {
        _dispatcherProvider = dispatcherProvider ?? throw new ArgumentNullException(nameof(dispatcherProvider));
        _dialogPresenter = dialogPresenter ?? throw new ArgumentNullException(nameof(dialogPresenter));
    }

    /// <inheritdoc />
    public DialogResultType ShowMessage(
        string message,
        string title,
        DialogButtons buttons = DialogButtons.Ok,
        DialogIcon icon = DialogIcon.Info,
        string? details = null,
        bool isDestructive = false)
    {
        var request = new DialogRequest(message ?? string.Empty, title ?? string.Empty, buttons, icon, details, isDestructive);
        return ExecuteOnUiThread(request);
    }

    /// <inheritdoc />
    public bool ShowConfirmation(
        string message,
        string title,
        DialogIcon icon = DialogIcon.Question,
        DialogButtons buttons = DialogButtons.YesNo,
        bool isDestructive = false)
    {
        DialogResultType result = ShowMessage(message, title, buttons, icon, details: null, isDestructive: isDestructive);
        return IsAffirmativeResult(result);
    }

    /// <inheritdoc />
    public void ShowError(
        string message,
        string title = "エラー",
        string? details = null)
    {
        _ = ShowMessage(message, title, DialogButtons.Ok, DialogIcon.Error, details, isDestructive: false);
    }

    /// <inheritdoc />
    public Task<DialogResultType> ShowMessageAsync(
        string message,
        string title,
        DialogButtons buttons = DialogButtons.Ok,
        DialogIcon icon = DialogIcon.Info,
        string? details = null,
        bool isDestructive = false)
    {
        var request = new DialogRequest(message ?? string.Empty, title ?? string.Empty, buttons, icon, details, isDestructive);
        return ExecuteOnUiThreadAsync(request);
    }

    /// <inheritdoc />
    public async Task<bool> ShowConfirmationAsync(
        string message,
        string title,
        DialogIcon icon = DialogIcon.Question,
        DialogButtons buttons = DialogButtons.YesNo,
        bool isDestructive = false)
    {
        DialogResultType result = await ShowMessageAsync(message, title, buttons, icon, details: null, isDestructive: isDestructive)
            .ConfigureAwait(false);
        return IsAffirmativeResult(result);
    }

    /// <inheritdoc />
    public Task ShowErrorAsync(
        string message,
        string title = "エラー",
        string? details = null)
    {
        return ShowMessageAsync(message, title, DialogButtons.Ok, DialogIcon.Error, details, isDestructive: false);
    }

    private DialogResultType ExecuteOnUiThread(DialogRequest request)
    {
        Dispatcher? dispatcher = _dispatcherProvider();
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            return GetSafeFallbackResult(request.Buttons);
        }

        if (dispatcher.CheckAccess())
        {
            return _dialogPresenter(request);
        }

        try
        {
            return dispatcher.Invoke(() => _dialogPresenter(request));
        }
        catch (TaskCanceledException)
        {
            // アプリケーション終了処理中のキャンセルは安全側フォールバックを返す
            return GetSafeFallbackResult(request.Buttons);
        }
    }

    private async Task<DialogResultType> ExecuteOnUiThreadAsync(DialogRequest request)
    {
        Dispatcher? dispatcher = _dispatcherProvider();
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            return GetSafeFallbackResult(request.Buttons);
        }

        if (dispatcher.CheckAccess())
        {
            return _dialogPresenter(request);
        }

        try
        {
            return await dispatcher.InvokeAsync(() => _dialogPresenter(request)).Task.ConfigureAwait(false);
        }
        catch (TaskCanceledException)
        {
            // アプリケーション終了処理中のキャンセルは安全側フォールバックを返す
            return GetSafeFallbackResult(request.Buttons);
        }
    }

    private static DialogResultType PresentWithCommonMessageDialog(DialogRequest request)
    {
        var dialog = CreateConfiguredDialog(request, ResolveOwnerWindow());
        _ = dialog.ShowDialog();
        return dialog.Result;
    }

    /// <summary>
    /// リクエストおよび解決済みオーナーウィンドウに基づき <see cref="CommonMessageDialog"/> インスタンスを生成・設定します
    /// </summary>
    /// <param name="request">ダイアログ表示リクエスト</param>
    /// <param name="owner">解決済みオーナーウィンドウ（未取得時は <see langword="null"/>）</param>
    /// <returns>構成済みの <see cref="CommonMessageDialog"/></returns>
    internal static CommonMessageDialog CreateConfiguredDialog(DialogRequest request, Window? owner)
    {
        var dialog = new CommonMessageDialog(
            request.Message,
            request.Title,
            request.Buttons,
            request.Icon,
            request.Details,
            request.IsDestructive);

        if (owner != null && !ReferenceEquals(owner, dialog))
        {
            try
            {
                dialog.Owner = owner;
                dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                dialog.ShowInTaskbar = false;
                return dialog;
            }
            catch (InvalidOperationException)
            {
                // 未表示または終了処理中のオーナーウィンドウ指定時は CenterScreen へ安全フォールバックする
            }
        }

        dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dialog.ShowInTaskbar = true;
        return dialog;
    }

    /// <summary>
    /// 現在の WPF アプリケーションから最適なオーナーウィンドウ（アクティブウィンドウ優先、フォールバックは MainWindow）を解決します
    /// </summary>
    /// <returns>有効なオーナーウィンドウ（取得できない場合は <see langword="null"/>）</returns>
    internal static Window? ResolveOwnerWindow()
    {
        var app = System.Windows.Application.Current;
        if (app == null)
        {
            return null;
        }

        var windows = app.Windows.OfType<Window>().ToArray();
        return ResolveOwnerWindowFromCandidates(windows, app.MainWindow);
    }

    /// <summary>
    /// 候補ウィンドウ群とメインウィンドウから最適なオーナーウィンドウを選定します
    /// </summary>
    /// <param name="windows">現在開いているウィンドウ一覧</param>
    /// <param name="mainWindow">アプリケーションのメインウィンドウ</param>
    /// <returns>有効なオーナーウィンドウ（該当がない場合は <see langword="null"/>）</returns>
    internal static Window? ResolveOwnerWindowFromCandidates(IEnumerable<Window> windows, Window? mainWindow)
    {
        Window? activeWindow = windows.FirstOrDefault(w => w.IsActive && w.IsLoaded && w.IsVisible);
        if (activeWindow != null)
        {
            return activeWindow;
        }

        if (mainWindow != null && mainWindow.IsLoaded && mainWindow.IsVisible)
        {
            return mainWindow;
        }

        return windows.FirstOrDefault(w => w.IsLoaded && w.IsVisible);
    }

    /// <summary>
    /// ヘッドレス環境やシャットダウン時などダイアログを表示できない場合の安全側フォールバック結果を返します
    /// </summary>
    /// <param name="buttons">要求されたボタン構成</param>
    /// <returns>安全側のダイアログ結果</returns>
    internal static DialogResultType GetSafeFallbackResult(DialogButtons buttons)
    {
        return buttons switch
        {
            DialogButtons.YesNo => DialogResultType.No,
            DialogButtons.OkCancel => DialogResultType.Cancel,
            _ => DialogResultType.Ok
        };
    }

    private static bool IsAffirmativeResult(DialogResultType result)
    {
        return result is DialogResultType.Yes or DialogResultType.Ok;
    }

    /// <summary>
    /// ダイアログ表示パラメータをまとめる内部リクエストレコード
    /// </summary>
    /// <param name="Message">本文メッセージ</param>
    /// <param name="Title">タイトル</param>
    /// <param name="Buttons">ボタン構成</param>
    /// <param name="Icon">アイコン種別</param>
    /// <param name="Details">詳細情報</param>
    /// <param name="IsDestructive">破壊的操作確認フラグ</param>
    internal sealed record DialogRequest(
        string Message,
        string Title,
        DialogButtons Buttons,
        DialogIcon Icon,
        string? Details,
        bool IsDestructive);
}
