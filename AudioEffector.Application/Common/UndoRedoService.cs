using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AudioEffector.Application.Common;

/// <summary>
/// <see cref="IUndoableOperation"/> をスタックで管理し、上限破棄・Redo クリア・操作合算・再入抑止・失敗時保護を提供する履歴管理サービス
/// </summary>
public sealed class UndoRedoService : IUndoRedoService
{
    /// <summary>
    /// 既定の履歴最大保持件数
    /// </summary>
    public const int DefaultMaxHistoryCount = 50;

    /// <summary>
    /// 既定の連続操作合算時間窓
    /// </summary>
    public static readonly TimeSpan DefaultMergeWindow = TimeSpan.FromMilliseconds(1500);

    private readonly object _gate = new();
    private readonly List<HistoryEntry> _undoStack = new();
    private readonly List<HistoryEntry> _redoStack = new();
    private readonly TimeSpan _mergeWindow;
    private readonly Func<DateTimeOffset> _clock;
    private bool _isExecuting;
    private long _clearGeneration;

    /// <summary>
    /// 既定設定（上限 50 件・合算時間窓 1500ms）でインスタンスを初期化します
    /// </summary>
    public UndoRedoService()
        : this(DefaultMaxHistoryCount, DefaultMergeWindow, static () => DateTimeOffset.UtcNow)
    {
    }

    /// <summary>
    /// 上限件数・合算時間窓・時刻プロバイダを指定してインスタンスを初期化します
    /// </summary>
    /// <param name="maxHistoryCount">履歴最大保持件数（1 以上）</param>
    /// <param name="mergeWindow">連続操作合算を許可する時間窓</param>
    /// <param name="clock">現在時刻プロバイダ（任意）</param>
    public UndoRedoService(
        int maxHistoryCount,
        TimeSpan? mergeWindow = null,
        Func<DateTimeOffset>? clock = null)
    {
        if (maxHistoryCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxHistoryCount), "履歴上限件数は 1 以上である必要があります。");
        }

        MaxHistoryCount = maxHistoryCount;
        _mergeWindow = mergeWindow ?? DefaultMergeWindow;
        _clock = clock ?? (static () => DateTimeOffset.UtcNow);
    }

    /// <inheritdoc/>
    public int MaxHistoryCount { get; }

    /// <inheritdoc/>
    public int UndoCount
    {
        get
        {
            lock (_gate)
            {
                return _undoStack.Count;
            }
        }
    }

    /// <inheritdoc/>
    public int RedoCount
    {
        get
        {
            lock (_gate)
            {
                return _redoStack.Count;
            }
        }
    }

    /// <inheritdoc/>
    public bool CanUndo
    {
        get
        {
            lock (_gate)
            {
                return !_isExecuting && _undoStack.Count > 0;
            }
        }
    }

    /// <inheritdoc/>
    public bool CanRedo
    {
        get
        {
            lock (_gate)
            {
                return !_isExecuting && _redoStack.Count > 0;
            }
        }
    }

    /// <inheritdoc/>
    public string? NextUndoDescription
    {
        get
        {
            lock (_gate)
            {
                return _undoStack.Count > 0 ? _undoStack[^1].Operation.Description : null;
            }
        }
    }

    /// <inheritdoc/>
    public string? NextRedoDescription
    {
        get
        {
            lock (_gate)
            {
                return _redoStack.Count > 0 ? _redoStack[^1].Operation.Description : null;
            }
        }
    }

    /// <inheritdoc/>
    public bool IsExecuting
    {
        get
        {
            lock (_gate)
            {
                return _isExecuting;
            }
        }
    }

    /// <inheritdoc/>
    public event EventHandler? StateChanged;

    /// <inheritdoc/>
    public void Record(IUndoableOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);

        DateTimeOffset now = _clock();
        lock (_gate)
        {
            if (_isExecuting)
            {
                return;
            }

            if (TryMergeWithTopUnsafe(operation, now))
            {
                _redoStack.Clear();
            }
            else
            {
                _undoStack.Add(new HistoryEntry(operation, now));
                TrimToMaxUnsafe(_undoStack);
                _redoStack.Clear();
            }
        }

        RaiseStateChanged();
    }

    /// <inheritdoc/>
    public Task<UndoRedoExecutionResult> UndoAsync(CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(isUndo: true, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<UndoRedoExecutionResult> RedoAsync(CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(isUndo: false, cancellationToken);
    }

    /// <inheritdoc/>
    public void Clear()
    {
        bool hadItems;
        lock (_gate)
        {
            hadItems = _undoStack.Count > 0 || _redoStack.Count > 0;
            _undoStack.Clear();
            _redoStack.Clear();
            _clearGeneration++;
        }

        if (hadItems)
        {
            RaiseStateChanged();
        }
    }

    private async Task<UndoRedoExecutionResult> ExecuteAsync(bool isUndo, CancellationToken cancellationToken)
    {
        HistoryEntry? entry;
        long startGeneration;
        lock (_gate)
        {
            List<HistoryEntry> source = isUndo ? _undoStack : _redoStack;
            if (_isExecuting || source.Count == 0)
            {
                return UndoRedoExecutionResult.NoOp;
            }

            entry = source[^1];
            source.RemoveAt(source.Count - 1);
            _isExecuting = true;
            startGeneration = _clearGeneration;
        }

        string description = entry.Operation.Description;
        UndoRedoExecutionResult result;
        try
        {
            RaiseStateChanged();

            if (isUndo)
            {
                await entry.Operation.UndoAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await entry.Operation.RedoAsync(cancellationToken).ConfigureAwait(false);
            }

            lock (_gate)
            {
                if (_clearGeneration == startGeneration)
                {
                    List<HistoryEntry> target = isUndo ? _redoStack : _undoStack;
                    target.Add(new HistoryEntry(entry.Operation, _clock()));
                    TrimToMaxUnsafe(target);
                }
            }

            result = new UndoRedoExecutionResult(Executed: true, Succeeded: true, Description: description);
        }
        catch (OperationCanceledException)
        {
            // キャンセル時も反対側スタックへ移動させず、当該エントリを破棄して不整合ループを防止する
            result = new UndoRedoExecutionResult(
                Executed: true,
                Succeeded: false,
                Description: description,
                ErrorMessage: isUndo
                    ? $"「{description}」を元に戻す処理がキャンセルされました。"
                    : $"「{description}」をやり直す処理がキャンセルされました。");
        }
        catch (Exception ex)
        {
            // 失敗時は反対側スタックへ移動せず、当該エントリを破棄して無限再失敗ループを防止する
            string context = isUndo
                ? $"「{description}」を元に戻せませんでした"
                : $"「{description}」をやり直せませんでした";
            string fallback = "対象データが他の操作で変更または削除された可能性があります。画面を最新の状態に更新してからご確認ください。";
            string message = UserFacingErrorMessageResolver.ResolveErrorMessage(ex, context, fallback);
            result = new UndoRedoExecutionResult(
                Executed: true,
                Succeeded: false,
                Description: description,
                ErrorMessage: message);
        }
        finally
        {
            lock (_gate)
            {
                _isExecuting = false;
            }

            RaiseStateChanged();
        }

        return result;
    }

    private bool TryMergeWithTopUnsafe(IUndoableOperation incoming, DateTimeOffset now)
    {
        if (_undoStack.Count == 0 || string.IsNullOrWhiteSpace(incoming.MergeKey))
        {
            return false;
        }

        HistoryEntry top = _undoStack[^1];
        if (!string.Equals(top.Operation.MergeKey, incoming.MergeKey, StringComparison.Ordinal))
        {
            return false;
        }

        TimeSpan elapsed = now - top.RecordedAt;
        if (elapsed < TimeSpan.Zero || elapsed > _mergeWindow)
        {
            return false;
        }

        if (!top.Operation.TryMerge(incoming))
        {
            return false;
        }

        _undoStack[^1] = new HistoryEntry(top.Operation, now);
        return true;
    }

    private void TrimToMaxUnsafe(List<HistoryEntry> stack)
    {
        while (stack.Count > MaxHistoryCount)
        {
            stack.RemoveAt(0);
        }
    }

    private void RaiseStateChanged()
    {
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed record HistoryEntry(IUndoableOperation Operation, DateTimeOffset RecordedAt);
}
