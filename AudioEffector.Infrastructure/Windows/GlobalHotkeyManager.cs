using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using AudioEffector.Application.Common;

namespace AudioEffector.Infrastructure.Windows;

/// <summary>
/// Win32 API（<c>RegisterHotKey</c> / <c>UnregisterHotKey</c>）を用いて
/// グローバルホットキーの登録・解除・メッセージディスパッチを管理するクラス
/// </summary>
public sealed class GlobalHotkeyManager : IGlobalHotkeyManager
{
    /// <summary>
    /// Win32 ホットキー押下通知メッセージ (<c>WM_HOTKEY</c>)
    /// </summary>
    public const int WmHotkey = 0x0312;

    /// <summary>
    /// キー押しっぱなし時の自動リピートを抑止する Win32 修飾子フラグ (<c>MOD_NOREPEAT</c>)
    /// </summary>
    internal const uint ModNoRepeat = 0x4000;

    /// <summary>
    /// ホットキー ID の開始オフセット（他コンポーネントの一時競合チェック用 ID との衝突回避用）
    /// </summary>
    private const int HotkeyIdBase = 0xA000;

    private const GlobalHotkeyModifiers RequiredGlobalModifierMask =
        GlobalHotkeyModifiers.Alt | GlobalHotkeyModifiers.Control | GlobalHotkeyModifiers.Windows;

    private const GlobalHotkeyModifiers ValidModifierMask =
        GlobalHotkeyModifiers.Alt | GlobalHotkeyModifiers.Control | GlobalHotkeyModifiers.Shift | GlobalHotkeyModifiers.Windows;

    private readonly Func<IntPtr, int, uint, uint, bool> _registerHotKey;
    private readonly Func<IntPtr, int, bool> _unregisterHotKey;
    private readonly IAppLogger? _logger;
    private readonly Dictionary<int, RegisteredHotkey> _registeredById = new();
    private readonly HashSet<(uint VirtualKeyCode, GlobalHotkeyModifiers Modifiers)> _registeredKeys = new();
    private List<GlobalHotkeyRegistrationRequest> _lastRequests = new();
    private IntPtr _windowHandle;
    private int _suspendCount;
    private bool _disposed;

    private sealed record RegisteredHotkey(
        int Id,
        GlobalHotkeyAction Action,
        uint VirtualKeyCode,
        GlobalHotkeyModifiers Modifiers);

    /// <summary>
    /// 既定の Win32 API 実装を使用してインスタンスを初期化します
    /// </summary>
    /// <param name="logger">アプリケーションロガー（任意）</param>
    public GlobalHotkeyManager(IAppLogger? logger = null)
        : this(RegisterHotKeyNative, UnregisterHotKeyNative, logger)
    {
    }

    /// <summary>
    /// Win32 API 呼び出しデリゲートを差し替えてインスタンスを初期化します（単体テスト用）
    /// </summary>
    /// <param name="registerHotKey"><c>RegisterHotKey</c> 互換デリゲート</param>
    /// <param name="unregisterHotKey"><c>UnregisterHotKey</c> 互換デリゲート</param>
    /// <param name="logger">アプリケーションロガー（任意）</param>
    internal GlobalHotkeyManager(
        Func<IntPtr, int, uint, uint, bool> registerHotKey,
        Func<IntPtr, int, bool> unregisterHotKey,
        IAppLogger? logger = null)
    {
        _registerHotKey = registerHotKey ?? throw new ArgumentNullException(nameof(registerHotKey));
        _unregisterHotKey = unregisterHotKey ?? throw new ArgumentNullException(nameof(unregisterHotKey));
        _logger = logger;
    }

    /// <inheritdoc />
    public bool IsAttached => !_disposed && _windowHandle != IntPtr.Zero;

    /// <inheritdoc />
    public bool IsSuspended => _suspendCount > 0;

    /// <inheritdoc />
    public event Action<GlobalHotkeyAction>? HotkeyPressed;

    /// <inheritdoc />
    public void Attach(IntPtr windowHandle)
    {
        if (_disposed)
        {
            return;
        }

        if (_windowHandle == windowHandle)
        {
            return;
        }

        UnregisterCurrentHotkeys();
        _windowHandle = windowHandle;
    }

    /// <inheritdoc />
    public void Detach()
    {
        UnregisterCurrentHotkeys();
        _lastRequests.Clear();
        _windowHandle = IntPtr.Zero;
        _suspendCount = 0;
    }

    /// <inheritdoc />
    public GlobalHotkeyRegistrationSummary RegisterHotkeys(IEnumerable<GlobalHotkeyRegistrationRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(requests);

        if (_disposed)
        {
            return GlobalHotkeyRegistrationSummary.Empty;
        }

        _lastRequests = new List<GlobalHotkeyRegistrationRequest>(requests);
        UnregisterCurrentHotkeys();

        if (_suspendCount > 0)
        {
            return GlobalHotkeyRegistrationSummary.Empty;
        }

        return ApplyRequests(_lastRequests);
    }

    /// <inheritdoc />
    public void UnregisterAll()
    {
        _lastRequests.Clear();
        UnregisterCurrentHotkeys();
    }

    /// <inheritdoc />
    public void Suspend()
    {
        if (_disposed)
        {
            return;
        }

        _suspendCount++;
        if (_suspendCount == 1)
        {
            UnregisterCurrentHotkeys();
        }
    }

    /// <inheritdoc />
    public void Resume()
    {
        if (_disposed || _suspendCount == 0)
        {
            return;
        }

        _suspendCount--;
        if (_suspendCount == 0 && _lastRequests.Count > 0 && _windowHandle != IntPtr.Zero)
        {
            ApplyRequests(_lastRequests);
        }
    }

    /// <inheritdoc />
    public bool IsRegistered(uint virtualKeyCode, GlobalHotkeyModifiers modifiers)
    {
        if (_disposed || virtualKeyCode == 0)
        {
            return false;
        }

        GlobalHotkeyModifiers normalizedModifiers = modifiers & ValidModifierMask;
        return _registeredKeys.Contains((virtualKeyCode, normalizedModifiers));
    }

    /// <inheritdoc />
    public bool HandleWindowMessage(int msg, IntPtr wParam)
    {
        if (_disposed || msg != WmHotkey)
        {
            return false;
        }

        int hotkeyId = unchecked((int)wParam.ToInt64());
        if (!_registeredById.TryGetValue(hotkeyId, out RegisteredHotkey? registered))
        {
            return false;
        }

        HotkeyPressed?.Invoke(registered.Action);
        return true;
    }

    /// <summary>
    /// 指定された登録要求がグローバルホットキーとして安全に登録可能かどうかを判定します
    /// </summary>
    /// <param name="request">判定対象の登録要求</param>
    /// <returns>登録可能な場合は <see langword="true"/></returns>
    public static bool IsSafeForGlobalRegistration(GlobalHotkeyRegistrationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.VirtualKeyCode == 0)
        {
            return false;
        }

        if (request.IsMediaKey)
        {
            return true;
        }

        GlobalHotkeyModifiers normalized = request.Modifiers & ValidModifierMask;
        return (normalized & RequiredGlobalModifierMask) != GlobalHotkeyModifiers.None;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Detach();
        _disposed = true;
    }

    private GlobalHotkeyRegistrationSummary ApplyRequests(IReadOnlyList<GlobalHotkeyRegistrationRequest> requests)
    {
        var registered = new List<GlobalHotkeyRegistrationEntry>();
        var skipped = new List<GlobalHotkeyRegistrationEntry>();
        var failed = new List<GlobalHotkeyRegistrationEntry>();

        if (_windowHandle == IntPtr.Zero)
        {
            foreach (GlobalHotkeyRegistrationRequest request in requests)
            {
                if (request.VirtualKeyCode == 0)
                {
                    continue;
                }

                skipped.Add(new GlobalHotkeyRegistrationEntry(
                    request.Action,
                    request.DisplayName,
                    request.KeyDisplayText,
                    GlobalHotkeySkipReason.NoWindowHandle));
            }

            return new GlobalHotkeyRegistrationSummary(registered, skipped, failed);
        }

        int nextId = HotkeyIdBase + 1;
        foreach (GlobalHotkeyRegistrationRequest request in requests)
        {
            if (request.VirtualKeyCode == 0)
            {
                continue;
            }

            if (!IsSafeForGlobalRegistration(request))
            {
                _logger?.Warn($"グローバルホットキー登録をスキップしました（単一キー保護）: {request.DisplayName} [{request.KeyDisplayText}]");
                skipped.Add(new GlobalHotkeyRegistrationEntry(
                    request.Action,
                    request.DisplayName,
                    request.KeyDisplayText,
                    GlobalHotkeySkipReason.SingleKeyNotAllowed));
                continue;
            }

            GlobalHotkeyModifiers normalizedModifiers = request.Modifiers & ValidModifierMask;
            if (_registeredKeys.Contains((request.VirtualKeyCode, normalizedModifiers)))
            {
                continue;
            }

            uint fsModifiers = (uint)normalizedModifiers;
            if (!request.AllowRepeat)
            {
                fsModifiers |= ModNoRepeat;
            }

            int hotkeyId = nextId++;
            bool success;
            try
            {
                success = _registerHotKey(_windowHandle, hotkeyId, fsModifiers, request.VirtualKeyCode);
            }
            catch (Exception ex)
            {
                _logger?.Warn($"グローバルホットキー登録中に例外が発生しました: {request.DisplayName} [{request.KeyDisplayText}] ({ex.Message})");
                success = false;
            }

            if (success)
            {
                _registeredById[hotkeyId] = new RegisteredHotkey(hotkeyId, request.Action, request.VirtualKeyCode, normalizedModifiers);
                _registeredKeys.Add((request.VirtualKeyCode, normalizedModifiers));
                registered.Add(new GlobalHotkeyRegistrationEntry(
                    request.Action,
                    request.DisplayName,
                    request.KeyDisplayText,
                    GlobalHotkeySkipReason.None));
            }
            else
            {
                _logger?.Warn($"グローバルホットキーの登録に失敗しました（他アプリ等と競合の可能性）: {request.DisplayName} [{request.KeyDisplayText}]");
                failed.Add(new GlobalHotkeyRegistrationEntry(
                    request.Action,
                    request.DisplayName,
                    request.KeyDisplayText,
                    GlobalHotkeySkipReason.RegistrationConflict));
            }
        }

        return new GlobalHotkeyRegistrationSummary(registered, skipped, failed);
    }

    private void UnregisterCurrentHotkeys()
    {
        if (_registeredById.Count == 0)
        {
            _registeredKeys.Clear();
            return;
        }

        if (_windowHandle != IntPtr.Zero)
        {
            foreach (int hotkeyId in _registeredById.Keys)
            {
                try
                {
                    _unregisterHotKey(_windowHandle, hotkeyId);
                }
                catch (Exception ex)
                {
                    _logger?.Warn($"グローバルホットキーの解除に失敗しました (ID={hotkeyId}): {ex.Message}");
                }
            }
        }

        _registeredById.Clear();
        _registeredKeys.Clear();
    }

    [DllImport("user32.dll", EntryPoint = "RegisterHotKey", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKeyNative(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", EntryPoint = "UnregisterHotKey", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKeyNative(IntPtr hWnd, int id);
}
