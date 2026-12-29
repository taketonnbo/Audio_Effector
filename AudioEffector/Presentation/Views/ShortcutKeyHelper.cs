using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AudioEffector.Application.Common;
using AudioEffector.Presentation.Settings;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// ハードウェアメディアキー（<c>WM_APPCOMMAND</c> / <see cref="Key"/>）およびキーボードショートカットの解決・判定を行うヘルパークラス
/// </summary>
public static class ShortcutKeyHelper
{
    /// <summary>
    /// Win32 アプリケーションコマンドメッセージ (<c>WM_APPCOMMAND</c>)
    /// </summary>
    public const int WM_APPCOMMAND = 0x0319;

    /// <summary>
    /// ミュート切替のアプリケーションコマンド定数
    /// </summary>
    public const int APPCOMMAND_VOLUME_MUTE = 8;

    /// <summary>
    /// 音量下げのアプリケーションコマンド定数
    /// </summary>
    public const int APPCOMMAND_VOLUME_DOWN = 9;

    /// <summary>
    /// 音量上げのアプリケーションコマンド定数
    /// </summary>
    public const int APPCOMMAND_VOLUME_UP = 10;

    /// <summary>
    /// 次の曲のアプリケーションコマンド定数
    /// </summary>
    public const int APPCOMMAND_MEDIA_NEXTTRACK = 11;

    /// <summary>
    /// 前の曲のアプリケーションコマンド定数
    /// </summary>
    public const int APPCOMMAND_MEDIA_PREVIOUSTRACK = 12;

    /// <summary>
    /// 停止のアプリケーションコマンド定数
    /// </summary>
    public const int APPCOMMAND_MEDIA_STOP = 13;

    /// <summary>
    /// 再生/一時停止のアプリケーションコマンド定数
    /// </summary>
    public const int APPCOMMAND_MEDIA_PLAY_PAUSE = 14;

    /// <summary>
    /// 再生のアプリケーションコマンド定数
    /// </summary>
    public const int APPCOMMAND_MEDIA_PLAY = 46;

    /// <summary>
    /// 一時停止のアプリケーションコマンド定数
    /// </summary>
    public const int APPCOMMAND_MEDIA_PAUSE = 47;

    private const int APPCOMMAND_MASK = 0x0FFF;

    private const ShortcutModifiers ValidModifiersMask =
        ShortcutModifiers.Alt | ShortcutModifiers.Control | ShortcutModifiers.Shift | ShortcutModifiers.Windows;

    /// <summary>
    /// <c>WM_APPCOMMAND</c> の <paramref name="lParam"/> からアプリケーションコマンド番号を抽出します
    /// </summary>
    /// <param name="lParam">Win32 メッセージの lParam</param>
    /// <returns>抽出されたコマンド番号</returns>
    public static int GetAppCommand(IntPtr lParam)
    {
        return (int)((lParam.ToInt64() >> 16) & APPCOMMAND_MASK);
    }

    /// <summary>
    /// アプリケーションコマンド番号を対応する WPF のメディア <see cref="Key"/> へ変換します
    /// </summary>
    /// <param name="appCommand">アプリケーションコマンド番号</param>
    /// <param name="key">変換後のメディアキー</param>
    /// <returns>対応するメディアキーが存在する場合は <c>true</c></returns>
    public static bool TryMapAppCommandToKey(int appCommand, out Key key)
    {
        switch (appCommand)
        {
            case APPCOMMAND_MEDIA_PLAY_PAUSE:
            case APPCOMMAND_MEDIA_PLAY:
            case APPCOMMAND_MEDIA_PAUSE:
                key = Key.MediaPlayPause;
                return true;
            case APPCOMMAND_MEDIA_STOP:
                key = Key.MediaStop;
                return true;
            case APPCOMMAND_MEDIA_NEXTTRACK:
                key = Key.MediaNextTrack;
                return true;
            case APPCOMMAND_MEDIA_PREVIOUSTRACK:
                key = Key.MediaPreviousTrack;
                return true;
            default:
                key = Key.None;
                return false;
        }
    }

    /// <summary>
    /// <see cref="KeyEventArgs"/> から IME 処理中・システムキー・デッドキーを考慮した実キーを解決します
    /// </summary>
    /// <param name="e">キーイベント引数</param>
    /// <returns>解決された実キー</returns>
    public static Key ResolveKey(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return ResolveKey(e.Key, e.SystemKey, e.ImeProcessedKey, e.DeadCharProcessedKey);
    }

    /// <summary>
    /// システムキー・IME処理キー・デッドキーを考慮して実キーを解決します
    /// </summary>
    /// <param name="key">基本キー</param>
    /// <param name="systemKey">システムキー</param>
    /// <param name="imeProcessedKey">IME処理キー</param>
    /// <param name="deadCharProcessedKey">デッドキー処理キー</param>
    /// <returns>解決された実キー</returns>
    public static Key ResolveKey(Key key, Key systemKey, Key imeProcessedKey, Key deadCharProcessedKey)
    {
        return key switch
        {
            Key.System => systemKey,
            Key.ImeProcessed => imeProcessedKey,
            Key.DeadCharProcessed => deadCharProcessedKey,
            _ => key
        };
    }

    /// <summary>
    /// ショートカットの主キーとして無視すべきキー（修飾キー単体やIMEモード切替キー等）かどうかを判定します
    /// </summary>
    /// <param name="key">判定対象キー</param>
    /// <returns>無視すべきキーの場合は <c>true</c></returns>
    public static bool IsIgnoredKey(Key key)
    {
        return key switch
        {
            Key.None => true,
            Key.System => true,
            Key.ImeProcessed => true,
            Key.DeadCharProcessed => true,
            Key.LeftCtrl => true,
            Key.RightCtrl => true,
            Key.LeftAlt => true,
            Key.RightAlt => true,
            Key.LeftShift => true,
            Key.RightShift => true,
            Key.LWin => true,
            Key.RWin => true,
            Key.ImeConvert => true,
            Key.ImeNonConvert => true,
            Key.ImeAccept => true,
            Key.ImeModeChange => true,
            Key.KanaMode => true,
            Key.KanjiMode => true,
            Key.JunjaMode => true,
            Key.FinalMode => true,
            Key.CapsLock => true,
            Key.NumLock => true,
            Key.Scroll => true,
            _ => false
        };
    }

    /// <summary>
    /// 指定されたキーがアプリ側で標準対応するハードウェアメディアキー（再生制御系）かどうかを判定します
    /// </summary>
    /// <param name="key">判定対象キー</param>
    /// <returns>標準対応するハードウェアメディアキーの場合は <c>true</c></returns>
    public static bool IsMediaKey(Key key)
    {
        return key switch
        {
            Key.MediaPlayPause => true,
            Key.MediaStop => true,
            Key.MediaNextTrack => true,
            Key.MediaPreviousTrack => true,
            _ => false
        };
    }

    /// <summary>
    /// ドメイン層のキーコード（整数値）を WPF の <see cref="Key"/> へ変換します（未定義値は <see cref="Key.None"/> へ安全フォールバック）
    /// </summary>
    /// <param name="keyCode">ドメイン層のキーコード</param>
    /// <returns>対応する WPF の <see cref="Key"/></returns>
    public static Key ToWpfKey(int keyCode)
    {
        return Enum.IsDefined(typeof(Key), keyCode) ? (Key)keyCode : Key.None;
    }

    /// <summary>
    /// WPF の <see cref="Key"/> をドメイン層のキーコード（整数値）へ変換します
    /// </summary>
    /// <param name="key">WPF のキー</param>
    /// <returns>ドメイン層のキーコード</returns>
    public static int FromWpfKey(Key key)
    {
        return (int)key;
    }

    /// <summary>
    /// ドメイン層の <see cref="ShortcutModifiers"/> を WPF の <see cref="ModifierKeys"/> へ変換します（定義外ビットはマスクして正規化）
    /// </summary>
    /// <param name="modifiers">ドメイン層の修飾キーフラグ</param>
    /// <returns>対応する WPF の <see cref="ModifierKeys"/></returns>
    public static ModifierKeys ToWpfModifiers(ShortcutModifiers modifiers)
    {
        return (ModifierKeys)(int)(modifiers & ValidModifiersMask);
    }

    /// <summary>
    /// WPF の <see cref="ModifierKeys"/> をドメイン層の <see cref="ShortcutModifiers"/> へ変換します
    /// </summary>
    /// <param name="modifiers">WPF の修飾キー</param>
    /// <returns>対応するドメイン層の <see cref="ShortcutModifiers"/></returns>
    public static ShortcutModifiers FromWpfModifiers(ModifierKeys modifiers)
    {
        return (ShortcutModifiers)(int)modifiers;
    }

    /// <summary>
    /// WPF の <see cref="Key"/> と <see cref="ModifierKeys"/> からドメイン層の <see cref="ShortcutKeyConfig"/> を生成します
    /// </summary>
    /// <param name="key">対象キー</param>
    /// <param name="modifiers">修飾キー</param>
    /// <returns>生成されたショートカット設定</returns>
    public static ShortcutKeyConfig CreateConfig(Key key, ModifierKeys modifiers)
    {
        return new ShortcutKeyConfig
        {
            Key = FromWpfKey(key),
            Modifiers = FromWpfModifiers(modifiers)
        };
    }

    /// <summary>
    /// ショートカット設定を表示用の文字列へ整形します
    /// </summary>
    /// <param name="config">ショートカット設定</param>
    /// <returns>表示用テキスト</returns>
    public static string FormatShortcutText(ShortcutKeyConfig? config)
    {
        if (config == null)
        {
            return "割り当てなし";
        }

        Key key = ToWpfKey(config.Key);
        if (key == Key.None)
        {
            return "割り当てなし";
        }

        ModifierKeys modifiers = ToWpfModifiers(config.Modifiers);
        string mods = string.Empty;
        if (modifiers.HasFlag(ModifierKeys.Control)) mods += "Ctrl + ";
        if (modifiers.HasFlag(ModifierKeys.Shift)) mods += "Shift + ";
        if (modifiers.HasFlag(ModifierKeys.Alt)) mods += "Alt + ";
        if (modifiers.HasFlag(ModifierKeys.Windows)) mods += "Win + ";

        return mods + FormatKeyName(key);
    }

    /// <summary>
    /// キーを表示用の可読名称へ整形します
    /// </summary>
    /// <param name="key">対象キー</param>
    /// <returns>キーの表示名</returns>
    public static string FormatKeyName(Key key)
    {
        return key switch
        {
            Key.MediaPlayPause => "MediaPlayPause (再生/一時停止)",
            Key.MediaStop => "MediaStop (停止)",
            Key.MediaNextTrack => "MediaNextTrack (次の曲)",
            Key.MediaPreviousTrack => "MediaPreviousTrack (前の曲)",
            Key.VolumeMute => "VolumeMute (ミュート)",
            Key.VolumeUp => "VolumeUp (音量上げ)",
            Key.VolumeDown => "VolumeDown (音量下げ)",
            _ => key.ToString()
        };
    }

    /// <summary>
    /// 指定された要素が編集可能な文字入力コントロールかどうかを判定します
    /// </summary>
    /// <param name="focusedElement">現在フォーカスを持つ要素</param>
    /// <returns>編集可能な文字入力コントロールの場合は <c>true</c></returns>
    public static bool IsTextInputFocused(IInputElement? focusedElement)
    {
        return focusedElement switch
        {
            TextBoxBase textBoxBase => !textBoxBase.IsReadOnly,
            PasswordBox => true,
            ComboBox comboBox => comboBox.IsEditable,
            _ => false
        };
    }

    /// <summary>
    /// 文字入力コントロールへのフォーカス中に、指定されたキー入力のショートカット発火をスキップすべきかどうかを判定します
    /// </summary>
    /// <param name="key">押下された実キー</param>
    /// <param name="modifiers">押下中の修飾キー</param>
    /// <param name="focusedElement">現在フォーカスを持つ要素</param>
    /// <returns>文字入力を優先してショートカット発火をスキップすべき場合は <c>true</c></returns>
    public static bool ShouldSkipForTextInput(Key key, ModifierKeys modifiers, IInputElement? focusedElement)
    {
        if (!IsTextInputFocused(focusedElement))
        {
            return false;
        }

        // ハードウェアメディアキーはテキスト入力中でも常に有効とする
        if (IsMediaKey(key))
        {
            return false;
        }

        // 修飾キーなし、または Shift のみの入力は通常の文字入力・Space・矢印移動を妨げないようスキップする
        return modifiers == ModifierKeys.None || modifiers == ModifierKeys.Shift;
    }

    /// <summary>
    /// WPF の <see cref="Key"/> を Win32 仮想キーコードへ変換します
    /// </summary>
    /// <param name="key">変換対象のキー</param>
    /// <returns>Win32 仮想キーコード（未割り当てや変換不可時は 0）</returns>
    public static uint ToVirtualKeyCode(Key key)
    {
        if (key == Key.None)
        {
            return 0;
        }

        int virtualKey = KeyInterop.VirtualKeyFromKey(key);
        return virtualKey > 0 ? (uint)virtualKey : 0;
    }

    /// <summary>
    /// <see cref="ShortcutModifiers"/> をグローバルホットキー用の <see cref="GlobalHotkeyModifiers"/> へ変換します
    /// </summary>
    /// <param name="modifiers">変換元の修飾キーフラグ</param>
    /// <returns>対応する <see cref="GlobalHotkeyModifiers"/></returns>
    public static GlobalHotkeyModifiers ToGlobalHotkeyModifiers(ShortcutModifiers modifiers)
    {
        return (GlobalHotkeyModifiers)(int)(modifiers & ValidModifiersMask);
    }

    /// <summary>
    /// WPF の <see cref="ModifierKeys"/> をグローバルホットキー用の <see cref="GlobalHotkeyModifiers"/> へ変換します
    /// </summary>
    /// <param name="modifiers">変換元の修飾キー</param>
    /// <returns>対応する <see cref="GlobalHotkeyModifiers"/></returns>
    public static GlobalHotkeyModifiers ToGlobalHotkeyModifiers(ModifierKeys modifiers)
    {
        return ToGlobalHotkeyModifiers(FromWpfModifiers(modifiers));
    }

    /// <summary>
    /// <see cref="UiSettings"/> の 7 操作ショートカット設定からグローバルホットキー登録要求一覧を構築します
    /// </summary>
    /// <param name="settings">UI 設定（null 時は空一覧）</param>
    /// <returns>グローバルホットキー登録要求一覧</returns>
    public static IReadOnlyList<GlobalHotkeyRegistrationRequest> BuildGlobalHotkeyRequests(UiSettings? settings)
    {
        if (settings == null)
        {
            return Array.Empty<GlobalHotkeyRegistrationRequest>();
        }

        return new[]
        {
            CreateGlobalHotkeyRequest(GlobalHotkeyAction.PlayPause, "再生 / 一時停止", settings.PlayPauseShortcut, allowRepeat: false),
            CreateGlobalHotkeyRequest(GlobalHotkeyAction.Stop, "停止", settings.StopShortcut, allowRepeat: false),
            CreateGlobalHotkeyRequest(GlobalHotkeyAction.Next, "次の曲へ", settings.NextShortcut, allowRepeat: false),
            CreateGlobalHotkeyRequest(GlobalHotkeyAction.Previous, "前の曲へ", settings.PreviousShortcut, allowRepeat: false),
            CreateGlobalHotkeyRequest(GlobalHotkeyAction.Mute, "ミュート切り替え", settings.MuteShortcut, allowRepeat: false),
            CreateGlobalHotkeyRequest(GlobalHotkeyAction.VolumeUp, "音量を上げる", settings.VolumeUpShortcut, allowRepeat: true),
            CreateGlobalHotkeyRequest(GlobalHotkeyAction.VolumeDown, "音量を下げる", settings.VolumeDownShortcut, allowRepeat: true),
        };
    }

    /// <summary>
    /// グローバルホットキー操作種別に対応するコマンドを実行します
    /// </summary>
    /// <param name="action">発火したグローバルホットキー操作種別</param>
    /// <param name="target">コマンド実行先</param>
    /// <returns>コマンドを実行した場合は <see langword="true"/></returns>
    public static bool TryExecuteGlobalHotkeyAction(GlobalHotkeyAction action, IShortcutCommandTarget? target)
    {
        if (target == null)
        {
            return false;
        }

        ICommand? command = action switch
        {
            GlobalHotkeyAction.PlayPause => target.TogglePlayPauseCommand,
            GlobalHotkeyAction.Stop => target.StopCommand,
            GlobalHotkeyAction.Next => target.NextCommand,
            GlobalHotkeyAction.Previous => target.PreviousCommand,
            GlobalHotkeyAction.Mute => target.ToggleMuteCommand,
            GlobalHotkeyAction.VolumeUp => target.IncreaseVolumeCommand,
            GlobalHotkeyAction.VolumeDown => target.DecreaseVolumeCommand,
            _ => null
        };

        if (command == null || !command.CanExecute(null))
        {
            return false;
        }

        command.Execute(null);
        return true;
    }

    private static GlobalHotkeyRegistrationRequest CreateGlobalHotkeyRequest(
        GlobalHotkeyAction action,
        string displayName,
        ShortcutKeyConfig? config,
        bool allowRepeat)
    {
        Key key = config != null ? ToWpfKey(config.Key) : Key.None;
        uint virtualKey = ToVirtualKeyCode(key);
        GlobalHotkeyModifiers modifiers = config != null
            ? ToGlobalHotkeyModifiers(config.Modifiers)
            : GlobalHotkeyModifiers.None;

        return new GlobalHotkeyRegistrationRequest(
            action,
            displayName,
            FormatShortcutText(config),
            virtualKey,
            modifiers,
            IsMediaKey(key),
            allowRepeat);
    }
}
