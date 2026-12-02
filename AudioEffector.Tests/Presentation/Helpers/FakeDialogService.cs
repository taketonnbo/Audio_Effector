using System.Collections.Generic;
using System.Threading.Tasks;
using AudioEffector.Presentation.Services;

namespace AudioEffector.Tests.Presentation.Helpers;

/// <summary>
/// 単体テスト用に <see cref="IDialogService"/> の呼び出し履歴を記録し、任意の戻り値を返すフェイク実装。
/// </summary>
internal sealed class FakeDialogService : IDialogService
{
    /// <summary>
    /// 確認ダイアログ呼び出し時に返す既定の戻り値。
    /// </summary>
    public bool ConfirmationResult { get; set; }

    /// <summary>
    /// メッセージダイアログ呼び出し時に返す既定の戻り値。
    /// </summary>
    public DialogResultType MessageResult { get; set; } = DialogResultType.Ok;

    /// <summary>
    /// 記録されたダイアログ呼び出し履歴。
    /// </summary>
    public List<DialogCallRecord> Calls { get; } = new();

    /// <inheritdoc />
    public DialogResultType ShowMessage(
        string message,
        string title,
        DialogButtons buttons = DialogButtons.Ok,
        DialogIcon icon = DialogIcon.Info,
        string? details = null,
        bool isDestructive = false)
    {
        Calls.Add(new DialogCallRecord(nameof(ShowMessage), message, title, buttons, icon, details, isDestructive));
        return MessageResult;
    }

    /// <inheritdoc />
    public bool ShowConfirmation(
        string message,
        string title,
        DialogIcon icon = DialogIcon.Question,
        DialogButtons buttons = DialogButtons.YesNo,
        bool isDestructive = false)
    {
        Calls.Add(new DialogCallRecord(nameof(ShowConfirmation), message, title, buttons, icon, null, isDestructive));
        return ConfirmationResult;
    }

    /// <inheritdoc />
    public void ShowError(
        string message,
        string title = "エラー",
        string? details = null)
    {
        Calls.Add(new DialogCallRecord(nameof(ShowError), message, title, DialogButtons.Ok, DialogIcon.Error, details, false));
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
        return Task.FromResult(ShowMessage(message, title, buttons, icon, details, isDestructive));
    }

    /// <inheritdoc />
    public Task<bool> ShowConfirmationAsync(
        string message,
        string title,
        DialogIcon icon = DialogIcon.Question,
        DialogButtons buttons = DialogButtons.YesNo,
        bool isDestructive = false)
    {
        return Task.FromResult(ShowConfirmation(message, title, icon, buttons, isDestructive));
    }

    /// <inheritdoc />
    public Task ShowErrorAsync(
        string message,
        string title = "エラー",
        string? details = null)
    {
        ShowError(message, title, details);
        return Task.CompletedTask;
    }

    /// <summary>
    /// <see cref="IDialogService"/> の 1 回の呼び出し引数を保持するレコード。
    /// </summary>
    /// <param name="MethodName">呼び出されたメソッド名。</param>
    /// <param name="Message">メッセージ本文。</param>
    /// <param name="Title">タイトル。</param>
    /// <param name="Buttons">ボタン構成。</param>
    /// <param name="Icon">アイコン種別。</param>
    /// <param name="Details">詳細テキスト。</param>
    /// <param name="IsDestructive">破壊的操作確認フラグ。</param>
    internal sealed record DialogCallRecord(
        string MethodName,
        string Message,
        string Title,
        DialogButtons Buttons,
        DialogIcon Icon,
        string? Details,
        bool IsDestructive);
}
