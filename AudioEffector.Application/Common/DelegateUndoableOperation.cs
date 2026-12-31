using System;
using System.Threading;
using System.Threading.Tasks;

namespace AudioEffector.Application.Common;

/// <summary>
/// デリゲートベースで可逆操作（<see cref="IUndoableOperation"/>）を構築するための汎用実装
/// </summary>
public sealed class DelegateUndoableOperation : IUndoableOperation
{
    private readonly Func<CancellationToken, Task> _undoAction;
    private readonly Func<IUndoableOperation, bool>? _tryMerge;
    private Func<CancellationToken, Task> _redoAction;

    /// <summary>
    /// 指定された操作名と Undo / Redo デリゲートでインスタンスを初期化します
    /// </summary>
    /// <param name="description">表示用操作名</param>
    /// <param name="undoAction">元に戻す処理</param>
    /// <param name="redoAction">やり直す処理</param>
    /// <param name="mergeKey">連続操作合算キー（任意）</param>
    /// <param name="tryMerge">後続操作との合算処理（任意）</param>
    public DelegateUndoableOperation(
        string description,
        Func<CancellationToken, Task> undoAction,
        Func<CancellationToken, Task> redoAction,
        string? mergeKey = null,
        Func<IUndoableOperation, bool>? tryMerge = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        _undoAction = undoAction ?? throw new ArgumentNullException(nameof(undoAction));
        _redoAction = redoAction ?? throw new ArgumentNullException(nameof(redoAction));
        Description = description.Trim();
        MergeKey = string.IsNullOrWhiteSpace(mergeKey) ? null : mergeKey.Trim();
        _tryMerge = tryMerge;
    }

    /// <inheritdoc/>
    public string Description { get; private set; }

    /// <inheritdoc/>
    public string? MergeKey { get; }

    /// <summary>
    /// 合算時に後続操作のやり直し処理と表示名を更新します
    /// </summary>
    /// <param name="newRedoAction">更新後のやり直し処理</param>
    /// <param name="newDescription">更新後の表示名（省略時は既存値を維持）</param>
    public void ReplaceRedoAction(Func<CancellationToken, Task> newRedoAction, string? newDescription = null)
    {
        _redoAction = newRedoAction ?? throw new ArgumentNullException(nameof(newRedoAction));
        if (!string.IsNullOrWhiteSpace(newDescription))
        {
            Description = newDescription.Trim();
        }
    }

    /// <inheritdoc/>
    public bool TryMerge(IUndoableOperation next)
    {
        ArgumentNullException.ThrowIfNull(next);
        return _tryMerge != null && _tryMerge(next);
    }

    /// <inheritdoc/>
    public Task UndoAsync(CancellationToken cancellationToken = default)
    {
        return _undoAction(cancellationToken);
    }

    /// <inheritdoc/>
    public Task RedoAsync(CancellationToken cancellationToken = default)
    {
        return _redoAction(cancellationToken);
    }
}
