using System.Threading.Tasks;

namespace AudioEffector.Presentation.Services;

/// <summary>
/// 共通カスタムダイアログに表示するアイコン種別
/// </summary>
public enum DialogIcon
{
    /// <summary>
    /// 情報通知アイコン
    /// </summary>
    Info,

    /// <summary>
    /// 警告通知アイコン
    /// </summary>
    Warning,

    /// <summary>
    /// エラー通知アイコン
    /// </summary>
    Error,

    /// <summary>
    /// 確認・質問アイコン
    /// </summary>
    Question
}

/// <summary>
/// 共通カスタムダイアログに表示するボタン構成
/// </summary>
public enum DialogButtons
{
    /// <summary>
    /// 「OK」ボタンのみ
    /// </summary>
    Ok,

    /// <summary>
    /// 「はい」「いいえ」ボタン
    /// </summary>
    YesNo,

    /// <summary>
    /// 「OK」「キャンセル」ボタン
    /// </summary>
    OkCancel
}

/// <summary>
/// 共通カスタムダイアログのユーザー選択結果
/// </summary>
public enum DialogResultType
{
    /// <summary>
    /// 「OK」が選択された
    /// </summary>
    Ok,

    /// <summary>
    /// 「キャンセル」が選択された、またはキャンセル操作で閉じられた
    /// </summary>
    Cancel,

    /// <summary>
    /// 「はい」が選択された
    /// </summary>
    Yes,

    /// <summary>
    /// 「いいえ」が選択された
    /// </summary>
    No
}

/// <summary>
/// テーマ準拠の共通カスタムダイアログ表示を提供するサービスインターフェース
/// </summary>
public interface IDialogService
{
    /// <summary>
    /// 指定されたメッセージ・ボタン構成・アイコンで共通ダイアログを同期表示します。
    /// </summary>
    /// <param name="message">本文メッセージ。</param>
    /// <param name="title">ダイアログタイトル。</param>
    /// <param name="buttons">表示するボタン構成。</param>
    /// <param name="icon">表示するアイコン種別。</param>
    /// <param name="details">折りたたみ表示する詳細情報（例外スタックトレース等）。未指定時は詳細エリアを非表示にします。</param>
    /// <param name="isDestructive">削除・初期化などの破壊的操作の確認かどうか。<see langword="true"/> の場合、安全側（「いいえ」／「キャンセル」）を既定ボタンとします。</param>
    /// <returns>ユーザーが選択したダイアログ結果。</returns>
    DialogResultType ShowMessage(
        string message,
        string title,
        DialogButtons buttons = DialogButtons.Ok,
        DialogIcon icon = DialogIcon.Info,
        string? details = null,
        bool isDestructive = false);

    /// <summary>
    /// 確認ダイアログを同期表示し、ユーザーが肯定応答（はい／OK）を選択したかどうかを返します。
    /// </summary>
    /// <param name="message">確認メッセージ本文。</param>
    /// <param name="title">ダイアログタイトル。</param>
    /// <param name="icon">表示するアイコン種別。</param>
    /// <param name="buttons">表示するボタン構成（既定は「はい」「いいえ」）。</param>
    /// <param name="isDestructive">削除・初期化などの破壊的操作の確認かどうか。<see langword="true"/> の場合、安全側（「いいえ」／「キャンセル」）を既定ボタンとします。</param>
    /// <returns>肯定応答（<see cref="DialogResultType.Yes"/> または <see cref="DialogResultType.Ok"/>）が選択された場合は <see langword="true"/>。</returns>
    bool ShowConfirmation(
        string message,
        string title,
        DialogIcon icon = DialogIcon.Question,
        DialogButtons buttons = DialogButtons.YesNo,
        bool isDestructive = false);

    /// <summary>
    /// エラーダイアログを同期表示します。
    /// </summary>
    /// <param name="message">エラーメッセージ本文。</param>
    /// <param name="title">ダイアログタイトル。</param>
    /// <param name="details">折りたたみ表示する詳細情報（例外スタックトレース等）。</param>
    void ShowError(
        string message,
        string title = "エラー",
        string? details = null);

    /// <summary>
    /// 指定されたメッセージ・ボタン構成・アイコンで共通ダイアログを非同期表示します。
    /// </summary>
    /// <param name="message">本文メッセージ。</param>
    /// <param name="title">ダイアログタイトル。</param>
    /// <param name="buttons">表示するボタン構成。</param>
    /// <param name="icon">表示するアイコン種別。</param>
    /// <param name="details">折りたたみ表示する詳細情報（例外スタックトレース等）。未指定時は詳細エリアを非表示にします。</param>
    /// <param name="isDestructive">削除・初期化などの破壊的操作の確認かどうか。<see langword="true"/> の場合、安全側（「いいえ」／「キャンセル」）を既定ボタンとします。</param>
    /// <returns>ユーザーが選択したダイアログ結果を返すタスク。</returns>
    Task<DialogResultType> ShowMessageAsync(
        string message,
        string title,
        DialogButtons buttons = DialogButtons.Ok,
        DialogIcon icon = DialogIcon.Info,
        string? details = null,
        bool isDestructive = false);

    /// <summary>
    /// 確認ダイアログを非同期表示し、ユーザーが肯定応答（はい／OK）を選択したかどうかを返します。
    /// </summary>
    /// <param name="message">確認メッセージ本文。</param>
    /// <param name="title">ダイアログタイトル。</param>
    /// <param name="icon">表示するアイコン種別。</param>
    /// <param name="buttons">表示するボタン構成（既定は「はい」「いいえ」）。</param>
    /// <param name="isDestructive">削除・初期化などの破壊的操作の確認かどうか。<see langword="true"/> の場合、安全側（「いいえ」／「キャンセル」）を既定ボタンとします。</param>
    /// <returns>肯定応答が選択された場合は <see langword="true"/> を返すタスク。</returns>
    Task<bool> ShowConfirmationAsync(
        string message,
        string title,
        DialogIcon icon = DialogIcon.Question,
        DialogButtons buttons = DialogButtons.YesNo,
        bool isDestructive = false);

    /// <summary>
    /// エラーダイアログを非同期表示します。
    /// </summary>
    /// <param name="message">エラーメッセージ本文。</param>
    /// <param name="title">ダイアログタイトル。</param>
    /// <param name="details">折りたたみ表示する詳細情報（例外スタックトレース等）。</param>
    /// <returns>ダイアログが閉じられた際に完了するタスク。</returns>
    Task ShowErrorAsync(
        string message,
        string title = "エラー",
        string? details = null);
}
