using System;
using System.Collections.Generic;
using System.Linq;

namespace AudioEffector.Application.Common;

/// <summary>
/// Windows のシステムワイド（グローバル）ホットキー登録・解除およびメッセージ処理を抽象化するポートインターフェース
/// </summary>
public interface IGlobalHotkeyManager : IDisposable
{
    /// <summary>
    /// Win32 ホットキー押下通知メッセージ (<c>WM_HOTKEY</c>)
    /// </summary>
    const int WmHotkey = 0x0312;

    /// <summary>
    /// ウィンドウハンドルが関連付けられているかどうか
    /// </summary>
    bool IsAttached { get; }

    /// <summary>
    /// ショートカット入力中などの理由で一時停止（サスペンド）中かどうか
    /// </summary>
    bool IsSuspended { get; }

    /// <summary>
    /// 直近のグローバルホットキー登録結果サマリーを取得します
    /// </summary>
    GlobalHotkeyRegistrationSummary LastSummary { get; }

    /// <summary>
    /// 登録済みのグローバルホットキーが押下された際に発火するイベント
    /// </summary>
    event Action<GlobalHotkeyAction>? HotkeyPressed;

    /// <summary>
    /// グローバルホットキーの登録・再登録（<see cref="Resume"/> 含む）・全解除により登録結果サマリーが更新された際に発火するイベント
    /// </summary>
    event Action<GlobalHotkeyRegistrationSummary>? RegistrationSummaryChanged;

    /// <summary>
    /// ホットキー受信先のウィンドウハンドルを関連付けます
    /// </summary>
    /// <param name="windowHandle">ウィンドウハンドル</param>
    void Attach(IntPtr windowHandle);

    /// <summary>
    /// 登録済みホットキーをすべて解除し、ウィンドウハンドルの関連付けを解除します
    /// </summary>
    void Detach();

    /// <summary>
    /// 既存のホットキーをすべて解除したうえで、指定された要求一覧をグローバルホットキーとして登録します
    /// </summary>
    /// <param name="requests">登録対象のショートカット要求一覧</param>
    /// <returns>登録・スキップ・失敗のサマリー</returns>
    GlobalHotkeyRegistrationSummary RegisterHotkeys(IEnumerable<GlobalHotkeyRegistrationRequest> requests);

    /// <summary>
    /// 登録済みのグローバルホットキーをすべて解除します
    /// </summary>
    void UnregisterAll();

    /// <summary>
    /// 現在の登録構成を保持したまま、一時的にすべてのグローバルホットキーを OS から解除します
    /// </summary>
    void Suspend();

    /// <summary>
    /// <see cref="Suspend"/> による一時停止を解除し、保持していた登録構成を再登録します
    /// </summary>
    void Resume();

    /// <summary>
    /// 指定された仮想キーコードおよび修飾キーが現在グローバルホットキーとして登録されているかどうかを判定します
    /// </summary>
    /// <param name="virtualKeyCode">Win32 仮想キーコード</param>
    /// <param name="modifiers">修飾キーフラグ</param>
    /// <returns>登録済みの場合は <see langword="true"/></returns>
    bool IsRegistered(uint virtualKeyCode, GlobalHotkeyModifiers modifiers);

    /// <summary>
    /// Win32 ウィンドウメッセージ（<c>WM_HOTKEY</c>）を処理します
    /// </summary>
    /// <param name="msg">Win32 メッセージ識別子</param>
    /// <param name="wParam">Win32 メッセージの wParam（ホットキー ID）</param>
    /// <returns>登録済みホットキーとして処理した場合は <see langword="true"/></returns>
    bool HandleWindowMessage(int msg, IntPtr wParam);
}

/// <summary>
/// グローバルホットキーで実行可能な再生操作の種別
/// </summary>
public enum GlobalHotkeyAction
{
    /// <summary>再生 / 一時停止</summary>
    PlayPause,

    /// <summary>停止</summary>
    Stop,

    /// <summary>次の曲へ</summary>
    Next,

    /// <summary>前の曲へ</summary>
    Previous,

    /// <summary>ミュート切り替え</summary>
    Mute,

    /// <summary>音量を上げる</summary>
    VolumeUp,

    /// <summary>音量を下げる</summary>
    VolumeDown
}

/// <summary>
/// Win32 <c>RegisterHotKey</c> とビット値互換の修飾キーフラグ
/// </summary>
[Flags]
public enum GlobalHotkeyModifiers
{
    /// <summary>修飾キーなし</summary>
    None = 0,

    /// <summary>Alt キー (<c>MOD_ALT</c>)</summary>
    Alt = 1,

    /// <summary>Ctrl キー (<c>MOD_CONTROL</c>)</summary>
    Control = 2,

    /// <summary>Shift キー (<c>MOD_SHIFT</c>)</summary>
    Shift = 4,

    /// <summary>Windows キー (<c>MOD_WIN</c>)</summary>
    Windows = 8
}

/// <summary>
/// グローバルホットキー登録のスキップまたは失敗理由
/// </summary>
public enum GlobalHotkeySkipReason
{
    /// <summary>登録成功（スキップ・失敗なし）</summary>
    None,

    /// <summary>キーが未割り当て</summary>
    Unassigned,

    /// <summary>修飾キー（Ctrl / Alt / Win）なしの通常単一キーのため安全上除外</summary>
    SingleKeyNotAllowed,

    /// <summary>他アプリまたはシステムとの競合等により OS 登録に失敗</summary>
    RegistrationConflict,

    /// <summary>対象ウィンドウハンドルが未確定のため登録不可</summary>
    NoWindowHandle
}

/// <summary>
/// グローバルホットキー登録要求を表す不変データ
/// </summary>
/// <param name="Action">実行対象の再生操作</param>
/// <param name="DisplayName">ユーザー案内用の操作表示名</param>
/// <param name="KeyDisplayText">ユーザー案内用のキー表記</param>
/// <param name="VirtualKeyCode">Win32 仮想キーコード（0 は未割り当て）</param>
/// <param name="Modifiers">修飾キーフラグ</param>
/// <param name="IsMediaKey">ハードウェアメディアキーかどうか</param>
/// <param name="AllowRepeat">キー押しっぱなし時のリピート発火を許容するかどうか</param>
public sealed record GlobalHotkeyRegistrationRequest(
    GlobalHotkeyAction Action,
    string DisplayName,
    string KeyDisplayText,
    uint VirtualKeyCode,
    GlobalHotkeyModifiers Modifiers,
    bool IsMediaKey,
    bool AllowRepeat);

/// <summary>
/// 個別ショートカットのグローバルホットキー登録結果を表す不変データ
/// </summary>
/// <param name="Action">対象の再生操作</param>
/// <param name="DisplayName">操作表示名</param>
/// <param name="KeyDisplayText">キー表記</param>
/// <param name="Reason">登録結果理由（成功時は <see cref="GlobalHotkeySkipReason.None"/>）</param>
public sealed record GlobalHotkeyRegistrationEntry(
    GlobalHotkeyAction Action,
    string DisplayName,
    string KeyDisplayText,
    GlobalHotkeySkipReason Reason);

/// <summary>
/// グローバルホットキー一括登録の結果サマリー
/// </summary>
/// <param name="Registered">OS へ正常に登録された操作一覧</param>
/// <param name="Skipped">安全ガード等によりスキップされた操作一覧（未割り当てを除く）</param>
/// <param name="Failed">OS 登録に失敗した（競合等）操作一覧</param>
public sealed record GlobalHotkeyRegistrationSummary(
    IReadOnlyList<GlobalHotkeyRegistrationEntry> Registered,
    IReadOnlyList<GlobalHotkeyRegistrationEntry> Skipped,
    IReadOnlyList<GlobalHotkeyRegistrationEntry> Failed)
{
    /// <summary>
    /// 登録・スキップ・失敗がすべて空のサマリー
    /// </summary>
    public static GlobalHotkeyRegistrationSummary Empty { get; } = new(
        Array.Empty<GlobalHotkeyRegistrationEntry>(),
        Array.Empty<GlobalHotkeyRegistrationEntry>(),
        Array.Empty<GlobalHotkeyRegistrationEntry>());

    /// <summary>
    /// スキップまたは登録失敗による警告が存在するかどうか
    /// </summary>
    public bool HasWarnings => Skipped.Count > 0 || Failed.Count > 0;

    /// <summary>
    /// スキップ・競合失敗の案内メッセージを構築します（警告がない場合は空文字）
    /// </summary>
    /// <returns>ユーザー向け案内メッセージ</returns>
    public string BuildWarningMessage()
    {
        if (!HasWarnings)
        {
            return string.Empty;
        }

        var parts = new List<string>(3);
        if (Failed.Count > 0)
        {
            string failedLabels = string.Join("、", Failed.Select(e => $"{e.DisplayName} ({e.KeyDisplayText})"));
            parts.Add($"他アプリ等と競合したため登録できませんでした: {failedLabels}");
        }

        if (Skipped.Count > 0)
        {
            var singleKeySkipped = Skipped.Where(e => e.Reason == GlobalHotkeySkipReason.SingleKeyNotAllowed).ToList();
            if (singleKeySkipped.Count > 0)
            {
                string skippedLabels = string.Join("、", singleKeySkipped.Select(e => $"{e.DisplayName} ({e.KeyDisplayText})"));
                parts.Add($"修飾キー（Ctrl / Alt / Win）なしの通常キーは誤動作防止のため除外されました: {skippedLabels}");
            }

            var noHandleSkipped = Skipped.Where(e => e.Reason == GlobalHotkeySkipReason.NoWindowHandle).ToList();
            if (noHandleSkipped.Count > 0)
            {
                string noHandleLabels = string.Join("、", noHandleSkipped.Select(e => $"{e.DisplayName} ({e.KeyDisplayText})"));
                parts.Add($"ウィンドウハンドル未確定のため登録できませんでした: {noHandleLabels}");
            }

            var otherSkipped = Skipped
                .Where(e => e.Reason != GlobalHotkeySkipReason.SingleKeyNotAllowed && e.Reason != GlobalHotkeySkipReason.NoWindowHandle)
                .ToList();
            if (otherSkipped.Count > 0)
            {
                string otherLabels = string.Join("、", otherSkipped.Select(e => $"{e.DisplayName} ({e.KeyDisplayText})"));
                parts.Add($"グローバル登録をスキップしました: {otherLabels}");
            }
        }

        return string.Join("\n", parts);
    }
}
