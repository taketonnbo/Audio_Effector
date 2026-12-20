using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.Themes;

namespace AudioEffector.Presentation.Services;

/// <summary>
/// OS 標準タイトルバーを持つ WPF ウィンドウに対して、DWM（<c>DwmSetWindowAttribute</c>）経由で
/// 現在の UI テーマ（Dark / Light / System）に連動したダークタイトルバーを適用するヘルパークラス
/// </summary>
public static class WindowThemeHelper
{
    /// <summary>
    /// Windows 10 20H1（Build 19041）以降のイマーシブダークモード属性 ID（<c>DWMWA_USE_IMMERSIVE_DARK_MODE</c>）
    /// </summary>
    internal const int DwmwaUseImmersiveDarkMode = 20;

    /// <summary>
    /// Windows 10 1809〜1909（Build 17763〜18363）向けの旧イマーシブダークモード属性 ID
    /// </summary>
    internal const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;

    private static readonly ConditionalWeakTable<Window, TitleBarThemeSubscription> Subscriptions = new();

    /// <summary>
    /// 対象ウィンドウの OS 標準タイトルバーを現在の UI テーマへ自動同期するよう登録します。
    /// 同一ウィンドウへの複数回呼び出しはべき等であり、<see cref="Window.Closed"/> 時に購読を確実に解除します。
    /// </summary>
    /// <param name="window">対象ウィンドウ</param>
    public static void EnableTitleBarTheme(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        EnableTitleBarThemeCore(
            window,
            ThemeManager.GetCurrentEffectiveTheme,
            handler => ThemeManager.ThemeChanged += handler,
            handler => ThemeManager.ThemeChanged -= handler,
            GetWindowHandle,
            SetDwmAttributeNative);
    }

    /// <summary>
    /// テスト用に依存性を差し替えて <see cref="Subscriptions"/> 管理下のべき等登録を実行します
    /// </summary>
    /// <param name="window">対象ウィンドウ</param>
    /// <param name="effectiveThemeProvider">現在の実効テーマを取得するデリゲート</param>
    /// <param name="subscribeThemeChanged">テーマ変更イベント購読デリゲート</param>
    /// <param name="unsubscribeThemeChanged">テーマ変更イベント購読解除デリゲート</param>
    /// <param name="handleProvider">ウィンドウハンドル取得デリゲート</param>
    /// <param name="dwmAttributeSetter">DWM 属性設定デリゲート</param>
    /// <param name="themeResolver">テーマ解決デリゲート（省略時は <see cref="ThemeManager.ResolveEffectiveTheme"/>）</param>
    /// <returns>新規登録された場合は <see langword="true"/>、登録済みでスキップした場合は <see langword="false"/></returns>
    internal static bool EnableTitleBarThemeCore(
        Window window,
        Func<ThemeType> effectiveThemeProvider,
        Action<EventHandler<ThemeType>> subscribeThemeChanged,
        Action<EventHandler<ThemeType>> unsubscribeThemeChanged,
        Func<Window, IntPtr> handleProvider,
        Func<IntPtr, int, int, int> dwmAttributeSetter,
        Func<ThemeType, ThemeType>? themeResolver = null)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (Subscriptions.TryGetValue(window, out _))
        {
            return false;
        }

        // window を強参照キャプチャしない静的メソッドを渡し、未クローズ破棄時の GC 回収を妨げない
        var subscription = new TitleBarThemeSubscription(
            window,
            effectiveThemeProvider,
            subscribeThemeChanged,
            unsubscribeThemeChanged,
            handleProvider,
            dwmAttributeSetter,
            RemoveSubscription,
            themeResolver);

        Subscriptions.Add(window, subscription);
        return true;
    }

    /// <summary>
    /// テスト用に、対象ウィンドウの購読に保持された解除コールバックが
    /// インスタンス強参照キャプチャを持たない静的デリゲートであるかを返します
    /// </summary>
    /// <param name="window">検証対象ウィンドウ</param>
    /// <returns>購読が存在し、かつ解除コールバックが非キャプチャであれば <see langword="true"/></returns>
    internal static bool IsSubscriptionOnDisposedNonCapturing(Window window)
    {
        return Subscriptions.TryGetValue(window, out TitleBarThemeSubscription? subscription)
            && subscription.IsOnDisposedNonCapturing;
    }

    /// <summary>
    /// テスト用に、GC 回収済み相当（ターゲット喪失済み <see cref="WeakReference{T}"/>）の購読を生成します
    /// </summary>
    /// <param name="subscribeThemeChanged">テーマ変更イベント購読デリゲート</param>
    /// <param name="unsubscribeThemeChanged">テーマ変更イベント購読解除デリゲート</param>
    /// <param name="onDisposed">解除時コールバック（任意）</param>
    internal static void AttachForCollectedWindowTesting(
        Action<EventHandler<ThemeType>> subscribeThemeChanged,
        Action<EventHandler<ThemeType>> unsubscribeThemeChanged,
        Action<Window>? onDisposed = null)
    {
        _ = new TitleBarThemeSubscription(
            new WeakReference<Window>(null!),
            static () => ThemeType.Dark,
            subscribeThemeChanged,
            unsubscribeThemeChanged,
            static _ => IntPtr.Zero,
            static (_, _, _) => 0,
            onDisposed);
    }

    /// <summary>
    /// 指定されたウィンドウに現在の実効テーマに応じた OS 標準タイトルバー配色を即時適用します
    /// </summary>
    /// <param name="window">対象ウィンドウ</param>
    /// <returns>DWM 属性の適用に成功した場合は <see langword="true"/></returns>
    public static bool ApplyTitleBarTheme(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return ApplyTitleBarTheme(window, ThemeManager.GetCurrentEffectiveTheme());
    }

    /// <summary>
    /// 指定されたウィンドウに指定テーマに応じた OS 標準タイトルバー配色を即時適用します
    /// </summary>
    /// <param name="window">対象ウィンドウ</param>
    /// <param name="theme">適用するテーマ（<see cref="ThemeType.System"/> は OS テーマ設定へ解決）</param>
    /// <returns>DWM 属性の適用に成功した場合は <see langword="true"/></returns>
    public static bool ApplyTitleBarTheme(Window window, ThemeType theme)
    {
        ArgumentNullException.ThrowIfNull(window);
        ThemeType effectiveTheme = ThemeManager.ResolveEffectiveTheme(theme);
        bool useDarkMode = effectiveTheme == ThemeType.Dark;
        return ApplyDarkModeToHandle(GetWindowHandle(window), useDarkMode, SetDwmAttributeNative);
    }

    /// <summary>
    /// テスト用に依存性を差し替えてウィンドウのタイトルバーテーマ同期を購読します
    /// </summary>
    /// <param name="window">対象ウィンドウ</param>
    /// <param name="effectiveThemeProvider">現在の実効テーマを取得するデリゲート</param>
    /// <param name="subscribeThemeChanged">テーマ変更イベント購読デリゲート</param>
    /// <param name="unsubscribeThemeChanged">テーマ変更イベント購読解除デリゲート</param>
    /// <param name="handleProvider">ウィンドウハンドル取得デリゲート</param>
    /// <param name="dwmAttributeSetter">DWM 属性設定デリゲート</param>
    /// <param name="themeResolver">テーマ解決デリゲート（省略時は <see cref="ThemeManager.ResolveEffectiveTheme"/>）</param>
    /// <returns>購読を明示解除するための <see cref="IDisposable"/></returns>
    internal static IDisposable Attach(
        Window window,
        Func<ThemeType> effectiveThemeProvider,
        Action<EventHandler<ThemeType>> subscribeThemeChanged,
        Action<EventHandler<ThemeType>> unsubscribeThemeChanged,
        Func<Window, IntPtr> handleProvider,
        Func<IntPtr, int, int, int> dwmAttributeSetter,
        Func<ThemeType, ThemeType>? themeResolver = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(effectiveThemeProvider);
        ArgumentNullException.ThrowIfNull(subscribeThemeChanged);
        ArgumentNullException.ThrowIfNull(unsubscribeThemeChanged);
        ArgumentNullException.ThrowIfNull(handleProvider);
        ArgumentNullException.ThrowIfNull(dwmAttributeSetter);

        var subscription = new TitleBarThemeSubscription(
            window,
            effectiveThemeProvider,
            subscribeThemeChanged,
            unsubscribeThemeChanged,
            handleProvider,
            dwmAttributeSetter,
            onDisposed: null,
            themeResolver);

        return new SubscriptionHandle(subscription.Detach);
    }

    /// <summary>
    /// 指定された HWND に対して DWM ダークタイトルバー属性を安全に適用します。
    /// 属性 20 が非ゼロ HRESULT を返した場合は旧属性 19 へフォールバックし、
    /// 非対応環境での相互運用例外は抑止して <see langword="false"/> を返します。
    /// </summary>
    /// <param name="hwnd">対象ウィンドウハンドル</param>
    /// <param name="useDarkMode">ダークモードを有効にする場合は <see langword="true"/></param>
    /// <param name="dwmAttributeSetter">DWM 属性設定デリゲート（省略時は Win32 API 呼び出し）</param>
    /// <returns>いずれかの属性適用が成功（HRESULT 0）した場合は <see langword="true"/></returns>
    internal static bool ApplyDarkModeToHandle(
        IntPtr hwnd,
        bool useDarkMode,
        Func<IntPtr, int, int, int>? dwmAttributeSetter = null)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        Func<IntPtr, int, int, int> setter = dwmAttributeSetter ?? SetDwmAttributeNative;
        int attributeValue = useDarkMode ? 1 : 0;

        try
        {
            int hresult = setter(hwnd, DwmwaUseImmersiveDarkMode, attributeValue);
            if (hresult == 0)
            {
                return true;
            }

            int fallbackHresult = setter(hwnd, DwmwaUseImmersiveDarkModeBefore20H1, attributeValue);
            return fallbackHresult == 0;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        catch (COMException)
        {
            return false;
        }
        catch (PlatformNotSupportedException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    private static void RemoveSubscription(Window window)
    {
        _ = Subscriptions.Remove(window);
    }

    private static IntPtr GetWindowHandle(Window window)
    {
        return new WindowInteropHelper(window).Handle;
    }

    private static int SetDwmAttributeNative(IntPtr hwnd, int attribute, int value)
    {
        return DwmSetWindowAttribute(hwnd, attribute, ref value, sizeof(int));
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int attributeSize);

    private sealed class SubscriptionHandle : IDisposable
    {
        private Action? _onDispose;

        public SubscriptionHandle(Action onDispose)
        {
            _onDispose = onDispose;
        }

        public void Dispose()
        {
            _onDispose?.Invoke();
            _onDispose = null;
        }
    }

    private sealed class TitleBarThemeSubscription
    {
        private readonly WeakReference<Window> _windowRef;
        private readonly Func<ThemeType> _effectiveThemeProvider;
        private readonly Action<EventHandler<ThemeType>> _unsubscribeThemeChanged;
        private readonly Func<Window, IntPtr> _handleProvider;
        private readonly Func<IntPtr, int, int, int> _dwmAttributeSetter;
        private readonly Func<ThemeType, ThemeType> _themeResolver;
        private readonly Action<Window>? _onDisposed;
        private int _disposed;

        public bool IsOnDisposedNonCapturing =>
            _onDisposed is null || (_onDisposed.Target is null && _onDisposed.Method.IsStatic);

        public TitleBarThemeSubscription(
            Window window,
            Func<ThemeType> effectiveThemeProvider,
            Action<EventHandler<ThemeType>> subscribeThemeChanged,
            Action<EventHandler<ThemeType>> unsubscribeThemeChanged,
            Func<Window, IntPtr> handleProvider,
            Func<IntPtr, int, int, int> dwmAttributeSetter,
            Action<Window>? onDisposed,
            Func<ThemeType, ThemeType>? themeResolver = null)
            : this(
                new WeakReference<Window>(window),
                effectiveThemeProvider,
                subscribeThemeChanged,
                unsubscribeThemeChanged,
                handleProvider,
                dwmAttributeSetter,
                onDisposed,
                themeResolver)
        {
            window.SourceInitialized += OnSourceInitialized;
            window.Closed += OnClosed;

            try
            {
                // 既に HWND が生成済みのウィンドウに対しては即座にテーマを反映する
                if (_handleProvider(window) != IntPtr.Zero)
                {
                    ApplyToWindow(window, _effectiveThemeProvider());
                }
            }
            catch
            {
                Detach();
                throw;
            }
        }

        public TitleBarThemeSubscription(
            WeakReference<Window> windowRef,
            Func<ThemeType> effectiveThemeProvider,
            Action<EventHandler<ThemeType>> subscribeThemeChanged,
            Action<EventHandler<ThemeType>> unsubscribeThemeChanged,
            Func<Window, IntPtr> handleProvider,
            Func<IntPtr, int, int, int> dwmAttributeSetter,
            Action<Window>? onDisposed,
            Func<ThemeType, ThemeType>? themeResolver = null)
        {
            _windowRef = windowRef;
            _effectiveThemeProvider = effectiveThemeProvider;
            _unsubscribeThemeChanged = unsubscribeThemeChanged;
            _handleProvider = handleProvider;
            _dwmAttributeSetter = dwmAttributeSetter;
            _themeResolver = themeResolver ?? ThemeManager.ResolveEffectiveTheme;
            _onDisposed = onDisposed;

            subscribeThemeChanged(OnThemeChanged);
        }

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            if (Volatile.Read(ref _disposed) != 0 || !_windowRef.TryGetTarget(out Window? window))
            {
                return;
            }

            ApplyToWindow(window, _effectiveThemeProvider());
        }

        private void OnThemeChanged(object? sender, ThemeType theme)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            if (!_windowRef.TryGetTarget(out Window? window))
            {
                Detach();
                return;
            }

            if (window.Dispatcher.CheckAccess())
            {
                ApplyToWindow(window, theme);
            }
            else if (!window.Dispatcher.HasShutdownStarted && !window.Dispatcher.HasShutdownFinished)
            {
                _ = window.Dispatcher.BeginInvoke(() =>
                {
                    if (Volatile.Read(ref _disposed) == 0 && _windowRef.TryGetTarget(out Window? currentWindow))
                    {
                        ApplyToWindow(currentWindow, theme);
                    }
                });
            }
        }

        private void OnClosed(object? sender, EventArgs e)
        {
            Detach();
        }

        private void ApplyToWindow(Window window, ThemeType theme)
        {
            IntPtr hwnd = _handleProvider(window);
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            bool useDarkMode = _themeResolver(theme) == ThemeType.Dark;
            _ = ApplyDarkModeToHandle(hwnd, useDarkMode, _dwmAttributeSetter);
        }

        public void Detach()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _unsubscribeThemeChanged(OnThemeChanged);

            if (_windowRef.TryGetTarget(out Window? window))
            {
                window.SourceInitialized -= OnSourceInitialized;
                window.Closed -= OnClosed;
                _onDisposed?.Invoke(window);
            }
        }
    }
}
