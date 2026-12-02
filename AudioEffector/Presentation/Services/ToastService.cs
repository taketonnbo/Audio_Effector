using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace AudioEffector.Presentation.Services;

/// <summary>
/// <see cref="ObservableCollection{T}"/> と自動消去タイマーを用いて非ブロッキング通知を管理する <see cref="IToastService"/> の WPF 実装
/// </summary>
public sealed class ToastService : IToastService
{
    /// <summary>
    /// 既定の自動消去表示時間（3.5 秒）
    /// </summary>
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromSeconds(3.5);

    /// <summary>
    /// 既定の最大同時表示件数（3 件）
    /// </summary>
    public const int DefaultMaxVisibleCount = 3;

    /// <summary>
    /// 同一種別・同一メッセージの短時間連打を集約する既定のデバウンス時間（500 ミリ秒）
    /// </summary>
    public static readonly TimeSpan DefaultDebounceWindow = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// 自動消去時の既定フェードアウト演出時間（220 ミリ秒）
    /// </summary>
    public static readonly TimeSpan DefaultFadeOutDuration = TimeSpan.FromMilliseconds(220);

    private readonly Func<Dispatcher?> _dispatcherProvider;
    private readonly Func<DateTimeOffset> _clock;
    private readonly int _maxVisibleCount;
    private readonly TimeSpan _defaultDuration;
    private readonly TimeSpan _debounceWindow;
    private readonly TimeSpan _fadeOutDuration;
    private readonly object _sync = new();
    private readonly Dictionary<Guid, Timer> _timers = new();
    private readonly Dictionary<(ToastType Type, string Message), (Guid Id, DateTimeOffset LastShownAt)> _recentByKey = new();
    private bool _disposed;

    /// <inheritdoc />
    public ObservableCollection<ToastNotification> Notifications { get; } = new();

    /// <summary>
    /// 現在の WPF アプリケーションの <see cref="Dispatcher"/> と既定設定を用いるインスタンスを初期化します
    /// </summary>
    public ToastService()
        : this(
            () => System.Windows.Application.Current?.Dispatcher,
            DefaultMaxVisibleCount,
            DefaultDuration,
            DefaultDebounceWindow,
            DefaultFadeOutDuration,
            () => DateTimeOffset.UtcNow)
    {
    }

    /// <summary>
    /// 任意の <see cref="Dispatcher"/> プロバイダや時間設定を指定してインスタンスを初期化します（単体テスト用）
    /// </summary>
    /// <param name="dispatcherProvider">ディスパッチャー取得デリゲート</param>
    /// <param name="maxVisibleCount">最大同時表示件数（1 以上）</param>
    /// <param name="defaultDuration">既定の自動消去表示時間</param>
    /// <param name="debounceWindow">同一メッセージ連打デバウンス時間</param>
    /// <param name="fadeOutDuration">自動消去時のフェードアウト演出時間</param>
    /// <param name="clock">現在時刻取得デリゲート</param>
    internal ToastService(
        Func<Dispatcher?> dispatcherProvider,
        int maxVisibleCount = DefaultMaxVisibleCount,
        TimeSpan? defaultDuration = null,
        TimeSpan? debounceWindow = null,
        TimeSpan? fadeOutDuration = null,
        Func<DateTimeOffset>? clock = null)
    {
        _dispatcherProvider = dispatcherProvider ?? throw new ArgumentNullException(nameof(dispatcherProvider));
        if (maxVisibleCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxVisibleCount), maxVisibleCount, "最大同時表示件数は 1 以上を指定してください。");
        }

        _maxVisibleCount = maxVisibleCount;
        _defaultDuration = defaultDuration.HasValue && defaultDuration.Value > TimeSpan.Zero
            ? defaultDuration.Value
            : DefaultDuration;
        _debounceWindow = debounceWindow.HasValue && debounceWindow.Value >= TimeSpan.Zero
            ? debounceWindow.Value
            : DefaultDebounceWindow;
        _fadeOutDuration = fadeOutDuration.HasValue && fadeOutDuration.Value >= TimeSpan.Zero
            ? fadeOutDuration.Value
            : DefaultFadeOutDuration;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <inheritdoc />
    public Guid ShowSuccess(string message, TimeSpan? duration = null)
        => ShowCore(ToastType.Success, message, duration);

    /// <inheritdoc />
    public Guid ShowInfo(string message, TimeSpan? duration = null)
        => ShowCore(ToastType.Info, message, duration);

    /// <inheritdoc />
    public Guid ShowWarning(string message, TimeSpan? duration = null)
        => ShowCore(ToastType.Warning, message, duration);

    /// <inheritdoc />
    public Guid ShowError(string message, TimeSpan? duration = null)
        => ShowCore(ToastType.Error, message, duration);

    /// <inheritdoc />
    public void Dismiss(Guid id)
    {
        if (id == Guid.Empty)
        {
            return;
        }

        ExecuteOnUiThread(() => DismissInternal(id), synchronous: true);
    }

    /// <inheritdoc />
    public void Clear()
    {
        ExecuteOnUiThread(ClearInternal, synchronous: true);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        List<Timer> timersToDispose;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            timersToDispose = new List<Timer>(_timers.Values);
            _timers.Clear();
            _recentByKey.Clear();
        }

        foreach (Timer timer in timersToDispose)
        {
            DisposeTimerSafe(timer);
        }

        Dispatcher? dispatcher = _dispatcherProvider();
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            lock (_sync)
            {
                Notifications.Clear();
            }

            return;
        }

        if (dispatcher.CheckAccess())
        {
            Notifications.Clear();
            return;
        }

        try
        {
            _ = dispatcher.BeginInvoke(() =>
            {
                if (!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
                {
                    Notifications.Clear();
                }
            });
        }
        catch (TaskCanceledException)
        {
            // 終了処理中のキャンセルは安全に無視する
        }
    }

    private Guid ShowCore(ToastType type, string message, TimeSpan? duration)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return Guid.Empty;
        }

        lock (_sync)
        {
            if (_disposed)
            {
                return Guid.Empty;
            }
        }

        string normalizedMessage = message.Trim();
        TimeSpan effectiveDuration = duration.HasValue && duration.Value > TimeSpan.Zero
            ? duration.Value
            : _defaultDuration;

        Guid resultId = Guid.Empty;
        ExecuteOnUiThread(
            () => resultId = AddOrDebounceOnUiThread(type, normalizedMessage, effectiveDuration),
            synchronous: true);
        return resultId;
    }

    private Guid AddOrDebounceOnUiThread(ToastType type, string normalizedMessage, TimeSpan effectiveDuration)
    {
        Timer? previousTimerToDispose = null;
        List<Timer>? evictedTimersToDispose = null;
        Guid notificationId;

        lock (_sync)
        {
            if (_disposed)
            {
                return Guid.Empty;
            }

            DateTimeOffset now = _clock();
            var key = (type, normalizedMessage);

            // 同一種別・同一メッセージの短時間連打は既存通知へ集約し、自動消去タイマーを延長する
            if (_debounceWindow > TimeSpan.Zero
                && _recentByKey.TryGetValue(key, out var recent)
                && (now - recent.LastShownAt) < _debounceWindow)
            {
                ToastNotification? existing = FindNotificationUnlocked(recent.Id);
                if (existing != null && !existing.IsClosing)
                {
                    _recentByKey[key] = (existing.Id, now);
                    previousTimerToDispose = ReplaceTimerUnlocked(existing.Id, CreateAutoDismissTimer(existing.Id, effectiveDuration));
                    notificationId = existing.Id;
                    goto CleanupTimers;
                }
            }

            // 最大同時表示件数を超過する場合は最古の通知を押し出す
            while (Notifications.Count >= _maxVisibleCount)
            {
                ToastNotification oldest = Notifications[0];
                Notifications.RemoveAt(0);
                RemoveRecentEntryIfMatchesUnlocked(oldest);
                if (_timers.Remove(oldest.Id, out Timer? oldestTimer))
                {
                    evictedTimersToDispose ??= new List<Timer>();
                    evictedTimersToDispose.Add(oldestTimer);
                }
            }

            var notification = new ToastNotification(Guid.NewGuid(), normalizedMessage, type, now, effectiveDuration);
            Notifications.Add(notification);
            _recentByKey[key] = (notification.Id, now);
            _timers[notification.Id] = CreateAutoDismissTimer(notification.Id, effectiveDuration);
            notificationId = notification.Id;
        }

    CleanupTimers:
        if (previousTimerToDispose != null)
        {
            DisposeTimerSafe(previousTimerToDispose);
        }

        if (evictedTimersToDispose != null)
        {
            foreach (Timer timer in evictedTimersToDispose)
            {
                DisposeTimerSafe(timer);
            }
        }

        return notificationId;
    }

    private Timer CreateAutoDismissTimer(Guid notificationId, TimeSpan dueTime)
    {
        return new Timer(
            static state =>
            {
                var (service, id) = ((ToastService Service, Guid Id))state!;
                service.OnAutoDismissTimerElapsed(id);
            },
            (this, notificationId),
            dueTime,
            Timeout.InfiniteTimeSpan);
    }

    private void OnAutoDismissTimerElapsed(Guid notificationId)
    {
        if (_fadeOutDuration <= TimeSpan.Zero)
        {
            ExecuteOnUiThread(() => DismissInternal(notificationId), synchronous: false);
            return;
        }

        ExecuteOnUiThread(() => BeginFadeOutAndScheduleRemoval(notificationId), synchronous: false);
    }

    private void BeginFadeOutAndScheduleRemoval(Guid notificationId)
    {
        Timer? previousTimerToDispose = null;

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            ToastNotification? target = FindNotificationUnlocked(notificationId);
            if (target == null)
            {
                return;
            }

            target.IsClosing = true;
            var removalTimer = new Timer(
                static state =>
                {
                    var (service, id) = ((ToastService Service, Guid Id))state!;
                    service.ExecuteOnUiThread(() => service.DismissInternal(id), synchronous: false);
                },
                (this, notificationId),
                _fadeOutDuration,
                Timeout.InfiniteTimeSpan);

            previousTimerToDispose = ReplaceTimerUnlocked(notificationId, removalTimer);
        }

        if (previousTimerToDispose != null)
        {
            DisposeTimerSafe(previousTimerToDispose);
        }
    }

    private void DismissInternal(Guid id)
    {
        Timer? timerToDispose = null;

        try
        {
            lock (_sync)
            {
                _ = _timers.Remove(id, out timerToDispose);

                ToastNotification? target = FindNotificationUnlocked(id);
                if (target != null)
                {
                    Notifications.Remove(target);
                    RemoveRecentEntryIfMatchesUnlocked(target);
                }
            }
        }
        finally
        {
            timerToDispose?.Dispose();
        }
    }

    private void ClearInternal()
    {
        List<Timer> timersToDispose;
        lock (_sync)
        {
            timersToDispose = new List<Timer>(_timers.Values);
            _timers.Clear();
            _recentByKey.Clear();
            Notifications.Clear();
        }

        foreach (Timer timer in timersToDispose)
        {
            DisposeTimerSafe(timer);
        }
    }

    private void ExecuteOnUiThread(Action action, bool synchronous)
    {
        Dispatcher? dispatcher = _dispatcherProvider();
        if (dispatcher == null)
        {
            action();
            return;
        }

        if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            if (synchronous)
            {
                // WpfUiDispatcher.Invoke と同様に、シャットダウン済み環境（テスト後の残骸 Dispatcher 等）での同期呼び出しは直接実行する
                action();
            }

            return;
        }

        if (dispatcher.CheckAccess())
        {
            action();
            return;
        }

        try
        {
            if (synchronous)
            {
                dispatcher.Invoke(action);
            }
            else
            {
                _ = dispatcher.BeginInvoke(action);
            }
        }
        catch (TaskCanceledException)
        {
            // アプリケーション終了処理中のキャンセルは安全に無視する
        }
    }

    private ToastNotification? FindNotificationUnlocked(Guid id)
    {
        for (int i = 0; i < Notifications.Count; i++)
        {
            if (Notifications[i].Id == id)
            {
                return Notifications[i];
            }
        }

        return null;
    }

    private Timer? ReplaceTimerUnlocked(Guid id, Timer newTimer)
    {
        _timers.TryGetValue(id, out Timer? previous);
        _timers[id] = newTimer;
        return previous;
    }

    private void RemoveRecentEntryIfMatchesUnlocked(ToastNotification notification)
    {
        var key = (notification.Type, notification.Message);
        if (_recentByKey.TryGetValue(key, out var recent) && recent.Id == notification.Id)
        {
            _recentByKey.Remove(key);
        }
    }

    private static void DisposeTimerSafe(Timer timer)
    {
        try
        {
            timer.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // 多重破棄は安全に無視する
        }
    }
}
