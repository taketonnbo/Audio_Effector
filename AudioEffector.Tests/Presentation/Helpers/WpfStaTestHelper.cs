using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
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

                if (System.Windows.Application.Current == null)
                {
                    _ = new System.Windows.Application
                    {
                        ShutdownMode = ShutdownMode.OnExplicitShutdown
                    };
                }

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
        var app = System.Windows.Application.Current ?? new System.Windows.Application
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown
        };

        var appResources = app.Resources;
        var entries = new (string Key, Func<object> Factory)[]
        {
            ("BoolToVis", () => new BoolToVisConverter()),
            ("InvertBool", () => new InvertBoolConverter()),
            ("IndexConverter", () => new IndexConverter()),
            ("IndexToZebraBackgroundConverter", () => new IndexToZebraBackgroundConverter()),
            ("IndexIsOddConverter", () => new IndexIsOddConverter()),
            ("ZeroToTransparent", () => new ZeroToTransparentConverter()),
            ("HeightToBorderThickness", () => new HeightToBorderThicknessConverter()),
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
