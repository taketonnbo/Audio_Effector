using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using AudioEffector.Presentation.Services;

namespace AudioEffector.Tests.Presentation.Helpers;

/// <summary>
/// 単体テスト用に <see cref="IToastService"/> の呼び出し履歴を記録するフェイク実装。
/// </summary>
internal sealed class FakeToastService : IToastService
{
    private readonly object _sync = new();
    private readonly List<ToastCallRecord> _calls = new();

    /// <inheritdoc />
    public ObservableCollection<ToastNotification> Notifications { get; } = new();

    /// <summary>
    /// 記録されたトースト呼び出し履歴のスナップショットを取得します。
    /// </summary>
    public IReadOnlyList<ToastCallRecord> Calls
    {
        get
        {
            lock (_sync)
            {
                return _calls.ToArray();
            }
        }
    }

    /// <summary>
    /// <see cref="Dispose"/> が呼び出されたかどうかを取得します。
    /// </summary>
    public bool IsDisposed { get; private set; }

    /// <inheritdoc />
    public Guid ShowSuccess(string message, TimeSpan? duration = null)
        => Record(nameof(ShowSuccess), ToastType.Success, message, duration);

    /// <inheritdoc />
    public Guid ShowInfo(string message, TimeSpan? duration = null)
        => Record(nameof(ShowInfo), ToastType.Info, message, duration);

    /// <inheritdoc />
    public Guid ShowWarning(string message, TimeSpan? duration = null)
        => Record(nameof(ShowWarning), ToastType.Warning, message, duration);

    /// <inheritdoc />
    public Guid ShowError(string message, TimeSpan? duration = null)
        => Record(nameof(ShowError), ToastType.Error, message, duration);

    /// <inheritdoc />
    public void Dismiss(Guid id)
    {
        lock (_sync)
        {
            for (int i = Notifications.Count - 1; i >= 0; i--)
            {
                if (Notifications[i].Id == id)
                {
                    Notifications.RemoveAt(i);
                }
            }
        }
    }

    /// <inheritdoc />
    public void Clear()
    {
        lock (_sync)
        {
            Notifications.Clear();
            _calls.Clear();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        IsDisposed = true;
    }

    private Guid Record(string methodName, ToastType type, string message, TimeSpan? duration)
    {
        if (IsDisposed || string.IsNullOrWhiteSpace(message))
        {
            return Guid.Empty;
        }

        Guid id = Guid.NewGuid();
        var record = new ToastCallRecord(methodName, type, message, duration);
        lock (_sync)
        {
            _calls.Add(record);
            Notifications.Add(new ToastNotification(
                id,
                message,
                type,
                DateTimeOffset.UtcNow,
                duration ?? TimeSpan.FromSeconds(3)));
        }

        return id;
    }

    /// <summary>
    /// <see cref="IToastService"/> の 1 回の呼び出し引数を保持するレコード。
    /// </summary>
    /// <param name="MethodName">呼び出されたメソッド名。</param>
    /// <param name="Type">トースト種別。</param>
    /// <param name="Message">メッセージ本文。</param>
    /// <param name="Duration">明示指定された表示時間。</param>
    internal sealed record ToastCallRecord(
        string MethodName,
        ToastType Type,
        string Message,
        TimeSpan? Duration);
}
