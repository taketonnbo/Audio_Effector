using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application;
using AudioEffector.Application.Common;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AudioEffector.Application.Tests.Common;

/// <summary>
/// <see cref="UndoRedoService"/> および <see cref="DelegateUndoableOperation"/> の挙動を検証する単体テストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class UndoRedoServiceTests
{
    /// <summary>
    /// Record した操作を Undo / Redo で正確に往復でき、状態プロパティとイベント通知が連動することを検証します
    /// </summary>
    [Fact]
    public async Task Record_Undo_Redo_往復で状態と表示名とイベントが更新されること()
    {
        // Arrange
        int value = 0;
        var sut = new UndoRedoService();
        int changedCount = 0;
        sut.StateChanged += (_, _) => changedCount++;

        var op = new DelegateUndoableOperation(
            "値を 1 に変更",
            _ => { value = 0; return Task.CompletedTask; },
            _ => { value = 1; return Task.CompletedTask; });

        // Act & Assert: Record
        value = 1;
        sut.Record(op);
        Assert.True(sut.CanUndo);
        Assert.False(sut.CanRedo);
        Assert.Equal("値を 1 に変更", sut.NextUndoDescription);
        Assert.Null(sut.NextRedoDescription);
        Assert.Equal(1, changedCount);

        // Act & Assert: Undo
        UndoRedoExecutionResult undoResult = await sut.UndoAsync();
        Assert.True(undoResult.Executed);
        Assert.True(undoResult.Succeeded);
        Assert.Equal("値を 1 に変更", undoResult.Description);
        Assert.Equal(0, value);
        Assert.False(sut.CanUndo);
        Assert.True(sut.CanRedo);
        Assert.Equal("値を 1 に変更", sut.NextRedoDescription);

        // Act & Assert: Redo
        UndoRedoExecutionResult redoResult = await sut.RedoAsync();
        Assert.True(redoResult.Executed);
        Assert.True(redoResult.Succeeded);
        Assert.Equal(1, value);
        Assert.True(sut.CanUndo);
        Assert.False(sut.CanRedo);
    }

    /// <summary>
    /// 新規操作を記録すると既存の Redo スタックがクリアされることを検証します
    /// </summary>
    [Fact]
    public async Task Record_新規操作記録時にRedoスタックがクリアされること()
    {
        // Arrange
        var sut = new UndoRedoService();
        sut.Record(CreateNoOp("操作A"));
        await sut.UndoAsync();
        Assert.True(sut.CanRedo);

        // Act
        sut.Record(CreateNoOp("操作B"));

        // Assert
        Assert.False(sut.CanRedo);
        Assert.Equal(0, sut.RedoCount);
        Assert.Equal("操作B", sut.NextUndoDescription);
    }

    /// <summary>
    /// 履歴上限を超過した際に最古のエントリから破棄されることを検証します
    /// </summary>
    [Fact]
    public async Task Record_上限超過時に最古エントリから破棄されること()
    {
        // Arrange
        var order = new List<string>();
        var sut = new UndoRedoService(maxHistoryCount: 2);
        sut.Record(new DelegateUndoableOperation("1", _ => { order.Add("1"); return Task.CompletedTask; }, _ => Task.CompletedTask));
        sut.Record(new DelegateUndoableOperation("2", _ => { order.Add("2"); return Task.CompletedTask; }, _ => Task.CompletedTask));
        sut.Record(new DelegateUndoableOperation("3", _ => { order.Add("3"); return Task.CompletedTask; }, _ => Task.CompletedTask));

        // Act
        Assert.Equal(2, sut.UndoCount);
        await sut.UndoAsync();
        await sut.UndoAsync();
        UndoRedoExecutionResult extra = await sut.UndoAsync();

        // Assert
        Assert.Equal(new[] { "3", "2" }, order);
        Assert.False(extra.Executed);
        Assert.True(extra.Succeeded);
    }

    /// <summary>
    /// Undo / Redo 実行中に再入で Record が呼ばれても新規履歴として記録されないことを検証します
    /// </summary>
    [Fact]
    public async Task UndoAsync_実行中の再入Recordが無視され終了後にガードが解除されること()
    {
        // Arrange
        var sut = new UndoRedoService();
        bool wasExecutingInside = false;
        sut.Record(new DelegateUndoableOperation(
            "親操作",
            _ =>
            {
                wasExecutingInside = sut.IsExecuting;
                sut.Record(CreateNoOp("再入ノイズ"));
                return Task.CompletedTask;
            },
            _ => Task.CompletedTask));

        // Act
        await sut.UndoAsync();

        // Assert
        Assert.True(wasExecutingInside);
        Assert.False(sut.IsExecuting);
        Assert.Equal(0, sut.UndoCount);
        Assert.Equal(1, sut.RedoCount);

        sut.Record(CreateNoOp("通常操作"));
        Assert.Equal(1, sut.UndoCount);
    }

    /// <summary>
    /// Undo 実行中に例外が発生した際、反対側スタックへ移動せず当該エントリが破棄され、日本語エラーメッセージとガード解除が保証されることを検証します
    /// </summary>
    [Fact]
    public async Task UndoAsync_例外発生時にRedoへ移動せず破棄されガード解除と日本語通知になること()
    {
        // Arrange
        var sut = new UndoRedoService();
        sut.Record(new DelegateUndoableOperation(
            "破損した操作",
            _ => throw new IOException("raw english io error"),
            _ => Task.CompletedTask));

        // Act
        UndoRedoExecutionResult result = await sut.UndoAsync();

        // Assert
        Assert.True(result.Executed);
        Assert.False(result.Succeeded);
        Assert.Equal("破損した操作", result.Description);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Contains("元に戻せませんでした", result.ErrorMessage);
        Assert.DoesNotContain("raw english", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, sut.UndoCount);
        Assert.Equal(0, sut.RedoCount);
        Assert.False(sut.IsExecuting);
    }

    /// <summary>
    /// キャンセル例外発生時にも反対側スタックへ移動せず破棄・ガード解除されることを検証します
    /// </summary>
    [Fact]
    public async Task RedoAsync_キャンセル発生時にUndoへ移動せず破棄されガード解除されること()
    {
        // Arrange
        var sut = new UndoRedoService();
        sut.Record(new DelegateUndoableOperation(
            "キャンセル操作",
            _ => Task.CompletedTask,
            _ => throw new OperationCanceledException()));
        await sut.UndoAsync();

        // Act
        UndoRedoExecutionResult result = await sut.RedoAsync();

        // Assert
        Assert.True(result.Executed);
        Assert.False(result.Succeeded);
        Assert.Contains("キャンセルされました", result.ErrorMessage);
        Assert.Equal(0, sut.UndoCount);
        Assert.Equal(0, sut.RedoCount);
        Assert.False(sut.IsExecuting);
    }

    /// <summary>
    /// 同一 MergeKey かつ時間窓内の操作が 1 エントリへ合算され、時間窓外や別キーは別エントリになることを検証します
    /// </summary>
    [Fact]
    public async Task Record_同一MergeKeyかつ時間窓内の連続操作が1エントリに合算されること()
    {
        // Arrange
        DateTimeOffset now = new(2026, 12, 31, 0, 0, 0, TimeSpan.Zero);
        int state = 0;
        var sut = new UndoRedoService(maxHistoryCount: 10, mergeWindow: TimeSpan.FromMilliseconds(1500), clock: () => now);

        DelegateUndoableOperation CreateStep(int before, int after)
        {
            DelegateUndoableOperation? op = null;
            op = new DelegateUndoableOperation(
                $"値を {after} に調整",
                _ => { state = before; return Task.CompletedTask; },
                _ => { state = after; return Task.CompletedTask; },
                mergeKey: "slider:0",
                tryMerge: next =>
                {
                    if (next is not DelegateUndoableOperation nextOp)
                    {
                        return false;
                    }

                    op!.ReplaceRedoAction(nextOp.RedoAsync, nextOp.Description);
                    return true;
                });
            return op;
        }

        // Act: 時間窓内で 0→1→2 と連続操作
        state = 1;
        sut.Record(CreateStep(0, 1));
        now = now.AddMilliseconds(500);
        state = 2;
        sut.Record(CreateStep(1, 2));

        // 時間窓超過後に 2→3
        now = now.AddMilliseconds(2000);
        state = 3;
        sut.Record(CreateStep(2, 3));

        // Assert
        Assert.Equal(2, sut.UndoCount);
        await sut.UndoAsync();
        Assert.Equal(2, state);
        await sut.UndoAsync();
        Assert.Equal(0, state);
        await sut.RedoAsync();
        Assert.Equal(2, state);
        await sut.RedoAsync();
        Assert.Equal(3, state);
    }

    /// <summary>
    /// Clear 呼び出しで Undo / Redo 両履歴が破棄され、空時は過剰通知しないことを検証します
    /// </summary>
    [Fact]
    public async Task Clear_両スタックが破棄され空時のClearでは通知しないこと()
    {
        // Arrange
        var sut = new UndoRedoService();
        int changedCount = 0;
        sut.StateChanged += (_, _) => changedCount++;

        // Act: 空で Clear
        sut.Clear();
        Assert.Equal(0, changedCount);

        sut.Record(CreateNoOp("操作1"));
        await sut.UndoAsync();
        changedCount = 0;

        // Act: 履歴ありで Clear
        sut.Clear();

        // Assert
        Assert.Equal(0, sut.UndoCount);
        Assert.Equal(0, sut.RedoCount);
        Assert.Equal(1, changedCount);
    }

    /// <summary>
    /// StateChanged 開始通知の購読者が例外を投げた場合でも、IsExecuting ガードが finally で確実に解除されて後続操作が継続できることを検証します
    /// </summary>
    [Fact]
    public async Task UndoAsync_StateChanged購読者例外時もIsExecutingが解除され継続できること()
    {
        // Arrange
        var sut = new UndoRedoService();
        sut.Record(CreateNoOp("操作1"));
        bool throwOnce = true;
        sut.StateChanged += (_, _) =>
        {
            if (throwOnce && sut.IsExecuting)
            {
                throwOnce = false;
                throw new InvalidOperationException("listener boom");
            }
        };

        // Act
        UndoRedoExecutionResult first = await sut.UndoAsync();

        // Assert
        Assert.True(first.Executed);
        Assert.False(first.Succeeded);
        Assert.False(sut.IsExecuting);
        Assert.Equal(0, sut.UndoCount);
        Assert.Equal(0, sut.RedoCount);

        // 後続の Record / Undo が固着せず機能すること
        sut.Record(CreateNoOp("操作2"));
        Assert.Equal(1, sut.UndoCount);
    }

    /// <summary>
    /// Undo 実行中に Clear が呼ばれた場合、完了後にエントリが Redo スタックへ再追加されないことを検証します
    /// </summary>
    [Fact]
    public async Task UndoAsync_実行中にClearが呼ばれた場合はRedoへ再追加されないこと()
    {
        // Arrange
        var sut = new UndoRedoService();
        sut.Record(new DelegateUndoableOperation(
            "実行中クリアテスト",
            _ =>
            {
                sut.Clear();
                return Task.CompletedTask;
            },
            _ => Task.CompletedTask));

        // Act
        UndoRedoExecutionResult result = await sut.UndoAsync();

        // Assert
        Assert.True(result.Succeeded);
        Assert.Equal(0, sut.UndoCount);
        Assert.Equal(0, sut.RedoCount);
    }

    /// <summary>
    /// DI コンテナ登録で <see cref="IUndoRedoService"/> が Singleton として登録されることを検証します
    /// </summary>
    [Fact]
    public void AddApplicationServices_IUndoRedoServiceがSingletonとして登録されること()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddApplicationServices();

        // Assert
        ServiceDescriptor? descriptor = null;
        foreach (ServiceDescriptor d in services)
        {
            if (d.ServiceType == typeof(IUndoRedoService))
            {
                descriptor = d;
                break;
            }
        }

        Assert.NotNull(descriptor);
        Assert.Equal(typeof(UndoRedoService), descriptor!.ImplementationType);
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
    }

    private static DelegateUndoableOperation CreateNoOp(string description)
    {
        return new DelegateUndoableOperation(
            description,
            _ => Task.CompletedTask,
            _ => Task.CompletedTask);
    }
}
