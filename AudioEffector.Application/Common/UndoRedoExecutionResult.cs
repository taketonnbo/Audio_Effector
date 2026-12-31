namespace AudioEffector.Application.Common;

/// <summary>
/// Undo / Redo 実行結果を表すレコード
/// </summary>
/// <param name="Executed">履歴エントリの実行が試行されたかどうか（空スタックや再入中は <see langword="false"/>）</param>
/// <param name="Succeeded">処理が成功したかどうか</param>
/// <param name="Description">対象となった操作名</param>
/// <param name="ErrorMessage">失敗時のユーザー向け日本語エラーメッセージ</param>
public sealed record UndoRedoExecutionResult(
    bool Executed,
    bool Succeeded,
    string? Description = null,
    string? ErrorMessage = null)
{
    /// <summary>
    /// 実行対象がなかった場合（空スタックまたは再入実行中）の結果を返します
    /// </summary>
    public static UndoRedoExecutionResult NoOp { get; } = new(Executed: false, Succeeded: true);
}
