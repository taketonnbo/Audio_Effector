using System;
using System.Collections.Generic;
using System.Windows.Input;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.Views;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// キーボードショートカット一覧ダイアログ（<see cref="ShortcutListDialog"/>）用の ViewModel
/// </summary>
public sealed class ShortcutListDialogViewModel : ViewModelBase
{
    /// <summary>カスタムショートカット未設定時の表示文字列</summary>
    internal const string UnassignedLabel = "未設定";

    /// <summary>
    /// 現在の UI 設定に基づくカスタム再生ショートカット一覧（7 項目）を取得します
    /// </summary>
    public IReadOnlyList<ShortcutListItem> CustomShortcuts { get; }

    /// <summary>
    /// アプリ標準の操作ショートカット一覧を取得します
    /// </summary>
    public IReadOnlyList<ShortcutListItem> StandardShortcuts { get; }

    /// <summary>
    /// グローバルショートカットが有効かどうかを取得します
    /// </summary>
    public bool EnableGlobalShortcuts { get; }

    /// <summary>
    /// グローバルショートカット状態の説明文を取得します
    /// </summary>
    public string GlobalShortcutsStatusText { get; }

    /// <summary>
    /// 「ショートカット設定を開く...」ボタン押下で設定画面へ遷移すべきかどうかを取得または設定します
    /// </summary>
    public bool OpenShortcutSettingsRequested { get; private set; }

    /// <summary>
    /// ダイアログを閉じる要求が発生した際に通知されるイベント
    /// </summary>
    public event EventHandler? CloseRequested;

    /// <summary>
    /// ショートカット設定を開くコマンドを取得します
    /// </summary>
    public ICommand OpenShortcutSettingsCommand { get; }

    /// <summary>
    /// 指定された UI 設定サービスから現在のショートカット設定を読み込んで初期化します
    /// </summary>
    /// <param name="uiSettingsService">UI 設定サービス（任意。省略時は既定設定を表示）</param>
    public ShortcutListDialogViewModel(IUiSettingsService? uiSettingsService = null)
        : this(LoadUiSettingsSafely(uiSettingsService))
    {
    }

    /// <summary>
    /// 指定された <see cref="UiSettings"/> からショートカット一覧を構築して初期化します
    /// </summary>
    /// <param name="settings">表示対象の UI 設定（<see langword="null"/> 時は既定設定）</param>
    public ShortcutListDialogViewModel(UiSettings? settings)
    {
        UiSettings effective = settings ?? new UiSettings();
        EnableGlobalShortcuts = effective.EnableGlobalShortcuts;
        GlobalShortcutsStatusText = effective.EnableGlobalShortcuts
            ? "グローバルショートカット: 有効（アプリ非アクティブ時も動作）"
            : "グローバルショートカット: 無効（アプリアクティブ時のみ動作）";

        CustomShortcuts = BuildCustomShortcuts(effective);
        StandardShortcuts = BuildStandardShortcuts();
        OpenShortcutSettingsCommand = new RelayCommand(_ =>
        {
            OpenShortcutSettingsRequested = true;
            CloseRequested?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>
    /// カスタムショートカット設定を一覧表示用の文字列へ整形します（未設定時は「未設定」）
    /// </summary>
    /// <param name="config">ショートカットキー設定</param>
    /// <returns>表示文字列と割り当て済みフラグのタプル</returns>
    internal static (string Display, bool IsAssigned) FormatCustomShortcut(ShortcutKeyConfig? config)
    {
        if (config == null || ShortcutKeyHelper.ToWpfKey(config.Key) == Key.None)
        {
            return (UnassignedLabel, false);
        }

        return (ShortcutKeyHelper.FormatShortcutText(config), true);
    }

    private static IReadOnlyList<ShortcutListItem> BuildCustomShortcuts(UiSettings settings)
    {
        return
        [
            CreateCustomItem("再生 / 一時停止", settings.PlayPauseShortcut, "現在の楽曲を再生または一時停止します"),
            CreateCustomItem("停止", settings.StopShortcut, "再生を停止し再生位置を先頭に戻します"),
            CreateCustomItem("次の曲", settings.NextShortcut, "再生キューの次の楽曲へ移動します"),
            CreateCustomItem("前の曲", settings.PreviousShortcut, "再生キューの前の楽曲へ移動します"),
            CreateCustomItem("ミュート切替", settings.MuteShortcut, "音声出力のミュートを切り替えます"),
            CreateCustomItem("音量を上げる", settings.VolumeUpShortcut, "出力音量を段階的に上げます（長押し対応）"),
            CreateCustomItem("音量を下げる", settings.VolumeDownShortcut, "出力音量を段階的に下げます（長押し対応）"),
        ];
    }

    private static ShortcutListItem CreateCustomItem(string actionName, ShortcutKeyConfig? config, string description)
    {
        (string display, bool isAssigned) = FormatCustomShortcut(config);
        return new ShortcutListItem(actionName, display, description, IsCustom: true, IsAssigned: isAssigned);
    }

    private static IReadOnlyList<ShortcutListItem> BuildStandardShortcuts()
    {
        return
        [
            new ShortcutListItem(
                "元に戻す (Undo)",
                "Ctrl + Z",
                "直近の対象操作（プレイリスト・お気に入り・タグ・EQ・LRC 編集）を元に戻します",
                IsCustom: false,
                IsAssigned: true),
            new ShortcutListItem(
                "やり直す (Redo)",
                "Ctrl + Y / Ctrl + Shift + Z",
                "元に戻した直近の対象操作をやり直します",
                IsCustom: false,
                IsAssigned: true),
            new ShortcutListItem(
                "グローバル検索",
                "Ctrl + K",
                "コマンドパレットを検索モードで開きます",
                IsCustom: false,
                IsAssigned: true),
            new ShortcutListItem(
                "コマンドパレット",
                "Ctrl + Shift + P",
                "コマンドパレットをコマンド実行モードで開きます",
                IsCustom: false,
                IsAssigned: true),
            new ShortcutListItem(
                "画面の最新化",
                "F5",
                "お気に入り・プレイリスト・タグ・統計などを最新状態へ更新します",
                IsCustom: false,
                IsAssigned: true),
            new ShortcutListItem(
                "戻る / 閉じる",
                "Esc",
                "フォーカスモード (Zen Mode) の終了、またはパレット／ダイアログを閉じます",
                IsCustom: false,
                IsAssigned: true),
            new ShortcutListItem(
                "パレット候補操作",
                "↑ / ↓ / Enter",
                "コマンドパレット表示中の候補選択および決定を行います",
                IsCustom: false,
                IsAssigned: true),
            new ShortcutListItem(
                "ハードウェアメディアキー",
                "MediaPlayPause / Stop / Next / Previous",
                "修飾キーなしで押下した際の標準メディア再生制御（カスタム設定が優先）",
                IsCustom: false,
                IsAssigned: true),
        ];
    }

    private static UiSettings LoadUiSettingsSafely(IUiSettingsService? uiSettingsService)
    {
        return uiSettingsService?.LoadSettings() ?? new UiSettings();
    }
}

/// <summary>
/// ショートカット一覧ダイアログの 1 行表示項目
/// </summary>
/// <param name="ActionName">操作名</param>
/// <param name="KeyDisplay">表示用ショートカットキー文字列（未割り当て時は「未設定」）</param>
/// <param name="Description">操作の説明</param>
/// <param name="IsCustom">ユーザー設定可能なカスタムショートカットかどうか</param>
/// <param name="IsAssigned">キーが割り当てられているかどうか</param>
public sealed record ShortcutListItem(
    string ActionName,
    string KeyDisplay,
    string Description,
    bool IsCustom,
    bool IsAssigned);
