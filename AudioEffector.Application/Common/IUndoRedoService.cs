using System;
using System.Threading;
using System.Threading.Tasks;

namespace AudioEffector.Application.Common;

/// <summary>
/// アプリケーション横断またはローカルスコープの Undo / Redo コマンド履歴を管理するサービスインターフェース
/// </summary>
public interface IUndoRedoService
{
    /// <summary>
    /// Undo 履歴スタックの最大保持件数
    /// </summary>
    int MaxHistoryCount { get; }

    /// <summary>
    /// 現在の Undo 履歴件数
    /// </summary>
    int UndoCount { get; }

    /// <summary>
    /// 現在の Redo 履歴件数
    /// </summary>
    int RedoCount { get; }

    /// <summary>
    /// 元に戻せる操作が存在するかどうか
    /// </summary>
    bool CanUndo { get; }

    /// <summary>
    /// やり直せる操作が存在するかどうか
    /// </summary>
    bool CanRedo { get; }

    /// <summary>
    /// 次に元に戻す操作の表示名（履歴が空の場合は <see langword="null"/>）
    /// </summary>
    string? NextUndoDescription { get; }

    /// <summary>
    /// 次にやり直す操作の表示名（履歴が空の場合は <see langword="null"/>）
    /// </summary>
    string? NextRedoDescription { get; }

    /// <summary>
    /// Undo または Redo の実行中（再入記録ガード中）かどうか
    /// </summary>
    bool IsExecuting { get; }

    /// <summary>
    /// 履歴件数・実行可能状態・実行中状態が変化した際に発生するイベント
    /// </summary>
    event EventHandler? StateChanged;

    /// <summary>
    /// 完了済みの可逆操作を履歴へ記録します（実行中ガード時は無視され、成功時は Redo 履歴をクリアします）
    /// </summary>
    /// <param name="operation">記録対象の可逆操作</param>
    void Record(IUndoableOperation operation);

    /// <summary>
    /// 直近の操作を元に戻します
    /// </summary>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>実行結果</returns>
    Task<UndoRedoExecutionResult> UndoAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 直近に取り消した操作をやり直します
    /// </summary>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>実行結果</returns>
    Task<UndoRedoExecutionResult> RedoAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Undo および Redo の両履歴をすべて破棄します
    /// </summary>
    void Clear();
}
