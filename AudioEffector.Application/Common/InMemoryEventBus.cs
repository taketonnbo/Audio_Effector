using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Events;

namespace AudioEffector.Application.Common;

/// <summary>
/// メモリ内（インプロセス）でアプリケーションイベントのディスパッチを行うイベントバス具象クラス
/// </summary>
public class InMemoryEventBus : IEventBus
{
    private readonly ConcurrentDictionary<Type, List<Delegate>> _subscribers = new();
    private readonly object _lock = new();

    /// <summary>
    /// 指定されたアプリケーションイベントを発行し、登録されたすべてのハンドラーを非同期で実行します
    /// </summary>
    /// <typeparam name="TEvent">発行するイベントの型</typeparam>
    /// <param name="applicationEvent">アプリケーションイベントインスタンス</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task PublishAsync<TEvent>(TEvent applicationEvent, CancellationToken cancellationToken = default)
        where TEvent : IApplicationEvent
    {
        ArgumentNullException.ThrowIfNull(applicationEvent);

        List<Delegate> handlers;
        lock (_lock)
        {
            if (!_subscribers.TryGetValue(typeof(TEvent), out var list) || list.Count == 0)
            {
                return;
            }

            handlers = new List<Delegate>(list);
        }

        var tasks = handlers
            .OfType<Func<TEvent, CancellationToken, Task>>()
            .Select(h => SafeExecuteHandlerAsync(h, applicationEvent, cancellationToken));

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private static async Task SafeExecuteHandlerAsync<TEvent>(
        Func<TEvent, CancellationToken, Task> handler,
        TEvent applicationEvent,
        CancellationToken cancellationToken)
    {
        try
        {
            await handler(applicationEvent, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // 個々のハンドラーの例外で他のハンドラーの実行が阻害されないよう保護
        }
    }

    /// <summary>
    /// 指定されたイベント型の通知を購読します
    /// </summary>
    /// <typeparam name="TEvent">購読するイベントの型</typeparam>
    /// <param name="handler">イベント受信時の非同期コールバック</param>
    public void Subscribe<TEvent>(Func<TEvent, CancellationToken, Task> handler)
        where TEvent : IApplicationEvent
    {
        ArgumentNullException.ThrowIfNull(handler);

        lock (_lock)
        {
            var list = _subscribers.GetOrAdd(typeof(TEvent), _ => new List<Delegate>());
            if (!list.Contains(handler))
            {
                list.Add(handler);
            }
        }
    }

    /// <summary>
    /// 指定されたイベント型の購読を解除します
    /// </summary>
    /// <typeparam name="TEvent">購読解除するイベントの型</typeparam>
    /// <param name="handler">解除対象のハンドラーコールバック</param>
    public void Unsubscribe<TEvent>(Func<TEvent, CancellationToken, Task> handler)
        where TEvent : IApplicationEvent
    {
        ArgumentNullException.ThrowIfNull(handler);

        lock (_lock)
        {
            if (_subscribers.TryGetValue(typeof(TEvent), out var list))
            {
                list.Remove(handler);
            }
        }
    }
}
