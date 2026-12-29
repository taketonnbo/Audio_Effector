using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using AudioEffector.Presentation.Converters;
using Xunit;

namespace AudioEffector.Tests.Presentation.Helpers;

/// <summary>
/// WPF ビュー／ウィンドウ／コントロールの単独 STA テスト実行、非同期待機、テーマ読み込み、および共通コンバーターリソース準備を標準化するヘルパークラス
/// </summary>
internal static class WpfStaTestHelper
{
    private const string AudioEffectorPackPrefix = "pack://application:,,,/AudioEffector;component/";
    private const string ThemesDirectoryPrefix = "Presentation/Themes/";

    /// <summary>
    /// <see cref="System.Windows.Application.Current"/> が未初期化の場合に <see cref="ShutdownMode.OnExplicitShutdown"/> で生成して返します。
    /// </summary>
    /// <returns>現在の <see cref="System.Windows.Application"/> インスタンス。</returns>
    public static System.Windows.Application EnsureApplication()
    {
        return System.Windows.Application.Current ?? new System.Windows.Application
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown
        };
    }

    /// <summary>
    /// STA スレッド上で <see cref="DispatcherSynchronizationContext"/> および <see cref="System.Windows.Application"/>（<see cref="ShutdownMode.OnExplicitShutdown"/>）を初期化したうえで処理を実行し、
    /// 終了時に必ず <see cref="Dispatcher.InvokeShutdown"/> を呼び出します。
    /// </summary>
    /// <param name="action">STA スレッド上で実行するテスト処理。</param>
    public static void RunInStaThread(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        Exception? threadEx = null;
        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

                _ = EnsureApplication();

                action();
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (threadEx != null)
        {
            ExceptionDispatchInfo.Capture(threadEx).Throw();
        }
    }

    /// <summary>
    /// STA スレッド上で <see cref="DispatcherSynchronizationContext"/> および <see cref="System.Windows.Application"/>（<see cref="ShutdownMode.OnExplicitShutdown"/>）を初期化したうえで
    /// 非同期テスト処理を <see cref="DispatcherFrame"/> ポンプ付きで実行し、終了時に必ず <see cref="Dispatcher.InvokeShutdown"/> を呼び出します。
    /// </summary>
    /// <param name="action">STA スレッド上で実行する非同期テスト処理。</param>
    /// <returns>STA スレッド上の非同期処理完了を表す <see cref="Task"/>。</returns>
    public static Task RunInStaThreadAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));

            Exception? capturedException = null;
            var frame = new DispatcherFrame();
            async void RunAsync()
            {
                try
                {
                    _ = EnsureApplication();
                    await action();
                }
                catch (Exception ex)
                {
                    capturedException = ex;
                }
                finally
                {
                    frame.Continue = false;
                }
            }

            try
            {
                dispatcher.BeginInvoke(new Action(RunAsync));
                Dispatcher.PushFrame(frame);
            }
            catch (Exception ex)
            {
                capturedException ??= ex;
            }
            finally
            {
                dispatcher.InvokeShutdown();

                if (capturedException != null)
                {
                    tcs.TrySetException(capturedException);
                }
                else
                {
                    tcs.TrySetResult();
                }
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    /// <summary>
    /// 現在の STA スレッドのメッセージポンプを <see cref="DispatcherFrame"/> で駆動しながら、指定タスクの完了をタイムアウト付きで安全に待機します。
    /// </summary>
    /// <param name="task">完了を待機する非同期タスク。</param>
    /// <param name="timeout">最大待機時間（正の <see cref="TimeSpan"/>）。</param>
    /// <param name="timeoutMessage">タイムアウト時のアサーション失敗メッセージ（省略時は既定メッセージ）。</param>
    public static void WaitForTaskWithDispatcherPump(Task task, TimeSpan timeout, string? timeoutMessage = null)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "タイムアウトは正の値を指定してください。");
        }

        if (task.IsCompleted)
        {
            return;
        }

        var dispatcher = Dispatcher.CurrentDispatcher;
        var frame = new DispatcherFrame();

        void StopFrame()
        {
            frame.Continue = false;
            if (!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
            {
                _ = dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => frame.Continue = false));
            }
        }

        using var cts = new CancellationTokenSource(timeout);
        using var reg = cts.Token.Register(StopFrame);

        _ = task.ContinueWith(_ => StopFrame(), TaskScheduler.Default);

        Dispatcher.PushFrame(frame);

        Assert.True(
            task.IsCompleted,
            timeoutMessage ?? $"非同期タスクがタイムアウト ({timeout.TotalMilliseconds:F0}ms) 内に完了しませんでした。");
    }

    /// <summary>
    /// 現在の STA スレッドの <see cref="Dispatcher"/> キューに積まれた処理を、指定された優先度まで <see cref="DispatcherFrame"/> で安全に消化します。
    /// </summary>
    /// <param name="priority">消化対象の <see cref="DispatcherPriority"/>（既定値: <see cref="DispatcherPriority.Background"/>）。</param>
    public static void FlushDispatcher(DispatcherPriority priority = DispatcherPriority.Background)
    {
        if (priority is DispatcherPriority.Invalid or DispatcherPriority.Inactive)
        {
            throw new ArgumentOutOfRangeException(nameof(priority), priority, "有効な DispatcherPriority を指定してください。");
        }

        var dispatcher = Dispatcher.CurrentDispatcher;
        if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            return;
        }

        var frame = new DispatcherFrame();
        _ = dispatcher.BeginInvoke(
            priority,
            new DispatcherOperationCallback(static state =>
            {
                ((DispatcherFrame)state).Continue = false;
                return null;
            }),
            frame);

        Dispatcher.PushFrame(frame);
    }

    /// <summary>
    /// 現在の STA スレッドのメッセージポンプを <see cref="DispatcherFrame"/> で駆動しながら、指定条件が成立するまでタイムアウト付きで待機します。
    /// </summary>
    /// <param name="condition">成立を待機する条件デリゲート。</param>
    /// <param name="timeout">最大待機時間（正の <see cref="TimeSpan"/>）。</param>
    /// <param name="timeoutMessage">タイムアウト時のアサーション失敗メッセージ（省略時は既定メッセージ）。</param>
    public static void WaitUntilWithDispatcherPump(Func<bool> condition, TimeSpan timeout, string? timeoutMessage = null)
    {
        ArgumentNullException.ThrowIfNull(condition);
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "タイムアウトは正の値を指定してください。");
        }

        if (condition())
        {
            return;
        }

        var dispatcher = Dispatcher.CurrentDispatcher;
        var frame = new DispatcherFrame();
        Exception? conditionEx = null;

        void StopFrame()
        {
            frame.Continue = false;
            if (!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
            {
                _ = dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => frame.Continue = false));
            }
        }

        using var cts = new CancellationTokenSource(timeout);
        using var reg = cts.Token.Register(StopFrame);

        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(10), DispatcherPriority.Background, (_, _) =>
        {
            try
            {
                if (cts.IsCancellationRequested || condition())
                {
                    StopFrame();
                }
            }
            catch (Exception ex)
            {
                conditionEx = ex;
                StopFrame();
            }
        }, dispatcher);

        timer.Start();
        try
        {
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            timer.Stop();
        }

        if (conditionEx != null)
        {
            ExceptionDispatchInfo.Capture(conditionEx).Throw();
        }

        Assert.True(
            condition(),
            timeoutMessage ?? $"条件がタイムアウト ({timeout.TotalMilliseconds:F0}ms) 内に成立しませんでした。");
    }

    /// <summary>
    /// 指定された <see cref="ICommand"/> の <see cref="ICommand.CanExecute(object?)"/> を確認したうえで実行し、
    /// 現在の STA <see cref="Dispatcher"/> キューを指定優先度まで消化します。
    /// </summary>
    /// <param name="command">実行対象のコマンド（<see langword="null"/> の場合は未実行として <see langword="false"/> を返します）。</param>
    /// <param name="parameter">コマンドへ渡すパラメータ。</param>
    /// <param name="priority">実行後に消化する <see cref="DispatcherPriority"/>。</param>
    /// <returns>コマンドが実行された場合は <see langword="true"/>、未実行の場合は <see langword="false"/>。</returns>
    public static bool InvokeCommandAndFlush(
        ICommand? command,
        object? parameter = null,
        DispatcherPriority priority = DispatcherPriority.Background)
    {
        if (command is null || !command.CanExecute(parameter))
        {
            FlushDispatcher(priority);
            return false;
        }

        command.Execute(parameter);
        FlushDispatcher(priority);
        return true;
    }

    /// <summary>
    /// WPF の <see cref="ButtonBase"/>（<see cref="Button"/>・<see cref="ToggleButton"/> 等）にバインドされたコマンドを
    /// 活性状態および <see cref="ICommand.CanExecute(object?)"/> を確認したうえで実行し、<see cref="Dispatcher"/> キューを消化します。
    /// </summary>
    /// <param name="button">コマンド実行対象の <see cref="ButtonBase"/>。</param>
    /// <param name="priority">実行後に消化する <see cref="DispatcherPriority"/>。</param>
    /// <param name="toggleCheckedState">
    /// <see cref="ToggleButton"/> の場合にコマンド実行直前で <see cref="ToggleButton.IsChecked"/> を反転するかどうか。
    /// コマンド側で ViewModel の bool プロパティをトグルする場合は二重反転を防ぐため既定値 <see langword="false"/> のまま使用し、
    /// UI 側の <see cref="ToggleButton.IsChecked"/> 変更を先に反映させたい場合のみ <see langword="true"/> を指定してください。
    /// </param>
    /// <returns>コマンドが実行された場合は <see langword="true"/>、非活性・未設定・実行不可の場合は <see langword="false"/>。</returns>
    public static bool InvokeControlCommandAndFlush(
        ButtonBase button,
        DispatcherPriority priority = DispatcherPriority.Background,
        bool toggleCheckedState = false)
    {
        ArgumentNullException.ThrowIfNull(button);

        var command = button.Command;
        if (!button.IsEnabled || command is null)
        {
            FlushDispatcher(priority);
            return false;
        }

        var parameter = button.CommandParameter;
        var target = button.CommandTarget ?? button;
        if (!CanExecuteCommand(command, parameter, target))
        {
            FlushDispatcher(priority);
            return false;
        }

        if (toggleCheckedState && button is ToggleButton toggleButton)
        {
            toggleButton.IsChecked = !(toggleButton.IsChecked ?? false);
        }

        ExecuteCommand(command, parameter, target);
        FlushDispatcher(priority);
        return true;
    }

    /// <summary>
    /// WPF の <see cref="MenuItem"/> にバインドされたコマンドを活性状態および <see cref="ICommand.CanExecute(object?)"/> を確認したうえで実行し、
    /// <see cref="Dispatcher"/> キューを消化します。
    /// </summary>
    /// <param name="menuItem">コマンド実行対象の <see cref="MenuItem"/>。</param>
    /// <param name="priority">実行後に消化する <see cref="DispatcherPriority"/>。</param>
    /// <param name="toggleCheckedState">
    /// <see cref="MenuItem.IsCheckable"/> が <see langword="true"/> の場合にコマンド実行直前で <see cref="MenuItem.IsChecked"/> を反転するかどうか。
    /// コマンド側でチェック状態を更新する場合は二重反転を防ぐため既定値 <see langword="false"/> のまま使用してください。
    /// </param>
    /// <returns>コマンドが実行された場合は <see langword="true"/>、非活性・未設定・実行不可の場合は <see langword="false"/>。</returns>
    public static bool InvokeMenuItemCommandAndFlush(
        MenuItem menuItem,
        DispatcherPriority priority = DispatcherPriority.Background,
        bool toggleCheckedState = false)
    {
        ArgumentNullException.ThrowIfNull(menuItem);

        var command = menuItem.Command;
        if (!menuItem.IsEnabled || command is null)
        {
            FlushDispatcher(priority);
            return false;
        }

        var parameter = menuItem.CommandParameter;
        var target = menuItem.CommandTarget ?? menuItem;
        if (!CanExecuteCommand(command, parameter, target))
        {
            FlushDispatcher(priority);
            return false;
        }

        if (toggleCheckedState && menuItem.IsCheckable)
        {
            menuItem.IsChecked = !menuItem.IsChecked;
        }

        ExecuteCommand(command, parameter, target);
        FlushDispatcher(priority);
        return true;
    }

    private static bool CanExecuteCommand(ICommand command, object? parameter, IInputElement target)
    {
        return command is RoutedCommand routedCommand
            ? routedCommand.CanExecute(parameter, target)
            : command.CanExecute(parameter);
    }

    private static void ExecuteCommand(ICommand command, object? parameter, IInputElement target)
    {
        if (command is RoutedCommand routedCommand)
        {
            routedCommand.Execute(parameter, target);
        }
        else
        {
            command.Execute(parameter);
        }
    }

    /// <summary>
    /// 指定されたテーマ XAML（例: <c>"Presentation/Themes/DarkTheme.xaml"</c> または <c>"DarkTheme.xaml"</c>）の <see cref="ResourceDictionary"/> を生成します。
    /// </summary>
    /// <param name="themePath">テーマ XAML の相対パス、ファイル名、または完全な <c>pack://</c> URI。</param>
    /// <returns>読み込み済みのテーマ <see cref="ResourceDictionary"/>。</returns>
    public static ResourceDictionary CreateThemeDictionary(string themePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(themePath);

        Uri sourceUri;
        if (themePath.StartsWith("pack://", StringComparison.OrdinalIgnoreCase))
        {
            sourceUri = new Uri(themePath, UriKind.Absolute);
        }
        else
        {
            string normalized = themePath.Replace('\\', '/').TrimStart('/');
            if (!normalized.Contains('/'))
            {
                normalized = ThemesDirectoryPrefix + normalized;
            }

            sourceUri = new Uri(AudioEffectorPackPrefix + normalized, UriKind.Absolute);
        }

        return new ResourceDictionary
        {
            Source = sourceUri
        };
    }

    /// <summary>
    /// <c>App.xaml</c> で定義されている共通コンバーターリソース（<c>BoolToVis</c> / <c>InvertBool</c> / <c>NullToVis</c> 等）を
    /// <see cref="System.Windows.Application.Current"/> のリソース辞書へ登録し、返却スコープの破棄時に元の状態へ復元します。
    /// </summary>
    /// <returns>破棄時に <see cref="System.Windows.Application.Resources"/> を元に戻す <see cref="IDisposable"/> スコープ。</returns>
    public static IDisposable EnsureAppConverterResources()
    {
        var app = EnsureApplication();

        var appResources = app.Resources;
        var entries = new (string Key, Func<object> Factory)[]
        {
            ("BoolToVis", () => new BoolToVisConverter()),
            ("InvertBool", () => new InvertBoolConverter()),
            ("IndexConverter", () => new IndexConverter()),
            ("IndexIsOddConverter", () => new IndexIsOddConverter()),
            ("EnumToBool", () => new EnumToBoolConverter()),
            ("NullToVis", () => new NullToVisConverter())
        };

        var previousValues = new List<(string Key, bool HadValue, object? PreviousValue)>(entries.Length);
        foreach (var (key, factory) in entries)
        {
            bool hadValue = appResources.Contains(key);
            object? previousValue = hadValue ? appResources[key] : null;
            previousValues.Add((key, hadValue, previousValue));
            appResources[key] = factory();
        }

        return new ResourceRestoreScope(appResources, previousValues);
    }

    private sealed class ResourceRestoreScope : IDisposable
    {
        private readonly ResourceDictionary _resources;
        private readonly List<(string Key, bool HadValue, object? PreviousValue)> _previousValues;
        private bool _disposed;

        public ResourceRestoreScope(
            ResourceDictionary resources,
            List<(string Key, bool HadValue, object? PreviousValue)> previousValues)
        {
            _resources = resources;
            _previousValues = previousValues;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var (key, hadValue, previousValue) in _previousValues)
            {
                if (hadValue)
                {
                    _resources[key] = previousValue;
                }
                else
                {
                    _resources.Remove(key);
                }
            }
        }
    }
}
