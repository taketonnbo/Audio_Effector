using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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

        if (Subscriptions.TryGetValue(window, out _))
        {
            return;
        }

        var subscription = new TitleBarThemeSubscription(
            window,
            ThemeManager.GetCurrentEffectiveTheme,
            handler => ThemeManager.ThemeChanged += handler,
            handler => ThemeManager.ThemeChanged -= handler,
            GetWindowHandle,
            SetDwmAttributeNative,
            () => Subscriptions.Remove(window));

        Subscriptions.Add(window, subscription);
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
        private readonly Action? _onDisposed;
        private bool _disposed;

        public TitleBarThemeSubscription(
            Window window,
            Func<ThemeType> effectiveThemeProvider,
            Action<EventHandler<ThemeType>> subscribeThemeChanged,
            Action<EventHandler<ThemeType>> unsubscribeThemeChanged,
            Func<Window, IntPtr> handleProvider,
            Func<IntPtr, int, int, int> dwmAttributeSetter,
            Action? onDisposed,
            Func<ThemeType, ThemeType>? themeResolver = null)
        {
            _windowRef = new WeakReference<Window>(window);
            _effectiveThemeProvider = effectiveThemeProvider;
            _unsubscribeThemeChanged = unsubscribeThemeChanged;
            _handleProvider = handleProvider;
            _dwmAttributeSetter = dwmAttributeSetter;
            _themeResolver = themeResolver ?? ThemeManager.ResolveEffectiveTheme;
            _onDisposed = onDisposed;

            window.SourceInitialized += OnSourceInitialized;
            window.Closed += OnClosed;
            subscribeThemeChanged(OnThemeChanged);

            // 既に HWND が生成済みのウィンドウに対しては即座にテーマを反映する
            if (_handleProvider(window) != IntPtr.Zero)
            {
                ApplyToWindow(window, _effectiveThemeProvider());
            }
        }

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            if (_disposed || !_windowRef.TryGetTarget(out Window? window))
            {
                return;
            }

            ApplyToWindow(window, _effectiveThemeProvider());
        }

        private void OnThemeChanged(object? sender, ThemeType theme)
        {
            if (_disposed)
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
                    if (!_disposed && _windowRef.TryGetTarget(out Window? currentWindow))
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
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _unsubscribeThemeChanged(OnThemeChanged);

            if (_windowRef.TryGetTarget(out Window? window))
            {
                window.SourceInitialized -= OnSourceInitialized;
                window.Closed -= OnClosed;
            }

            _onDisposed?.Invoke();
        }
    }
}
