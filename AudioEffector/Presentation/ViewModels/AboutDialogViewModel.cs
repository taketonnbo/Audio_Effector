using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using AudioEffector.Presentation.Services;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// アプリケーション情報・バージョン・ライセンス・サードパーティ通知を表示する <see cref="Views.AboutDialog"/> 用の ViewModel
/// </summary>
public sealed class AboutDialogViewModel : ViewModelBase
{
    /// <summary>ライセンスファイル（LICENSE）の既定ファイル名</summary>
    internal const string LicenseFileName = "LICENSE";

    /// <summary>サードパーティ通知ファイル（THIRD-PARTY-NOTICES.md）の既定ファイル名</summary>
    internal const string ThirdPartyNoticesFileName = "THIRD-PARTY-NOTICES.md";

    /// <summary>ライセンスファイル不在時のフォールバック案内メッセージ</summary>
    internal const string LicenseFallbackMessage =
        "ライセンスファイル（LICENSE）が見つかりませんでした。\n配布パッケージまたは公式リポジトリの LICENSE をご確認ください。";

    /// <summary>サードパーティ通知ファイル不在時のフォールバック案内メッセージ</summary>
    internal const string ThirdPartyNoticesFallbackMessage =
        "サードパーティ通知ファイル（THIRD-PARTY-NOTICES.md）が見つかりませんでした。\n配布パッケージまたは公式リポジトリの THIRD-PARTY-NOTICES.md をご確認ください。";

    /// <summary>バージョン情報コピー成功メッセージ</summary>
    internal const string CopySuccessMessage = "バージョン情報をクリップボードにコピーしました";

    /// <summary>バージョン情報コピー失敗メッセージ</summary>
    internal const string CopyFailureMessage = "バージョン情報のコピーに失敗しました";

    private readonly IToastService? _toastService;
    private readonly Func<string, bool>? _clipboardWriter;
    private int _selectedDocumentTabIndex;

    /// <summary>
    /// アプリケーション名を取得します
    /// </summary>
    public string AppName { get; } = "Audio Effector";

    /// <summary>
    /// 表示用のバージョン文字列を取得します
    /// </summary>
    public string VersionDisplay { get; }

    /// <summary>
    /// 実行中ランタイム（.NET バージョン）の表示文字列を取得します
    /// </summary>
    public string RuntimeDisplay { get; }

    /// <summary>
    /// 実行中 OS の表示文字列を取得します
    /// </summary>
    public string OsDisplay { get; }

    /// <summary>
    /// コピーライト表記を取得します
    /// </summary>
    public string CopyrightDisplay { get; }

    /// <summary>
    /// <c>LICENSE</c> ファイル本文（不在時はフォールバック案内文）を取得します
    /// </summary>
    public string LicenseText { get; }

    /// <summary>
    /// <c>THIRD-PARTY-NOTICES.md</c> ファイル本文（不在時はフォールバック案内文）を取得します
    /// </summary>
    public string ThirdPartyNoticesText { get; }

    /// <summary>
    /// <c>LICENSE</c> ファイルがフォールバック案内表示中かどうかを取得します
    /// </summary>
    public bool IsLicenseFallback { get; }

    /// <summary>
    /// <c>THIRD-PARTY-NOTICES.md</c> ファイルがフォールバック案内表示中かどうかを取得します
    /// </summary>
    public bool IsThirdPartyNoticesFallback { get; }

    /// <summary>
    /// 現在選択中のライセンス文書タブ（0: LICENSE、1: THIRD-PARTY-NOTICES.md）を取得または設定します
    /// </summary>
    public int SelectedDocumentTabIndex
    {
        get => _selectedDocumentTabIndex;
        set
        {
            int normalized = value == 1 ? 1 : 0;
            if (SetProperty(ref _selectedDocumentTabIndex, normalized))
            {
                OnPropertyChanged(nameof(IsLicenseTabSelected));
                OnPropertyChanged(nameof(IsThirdPartyNoticesTabSelected));
            }
        }
    }

    /// <summary>
    /// LICENSE タブが選択されているかどうかを取得します
    /// </summary>
    public bool IsLicenseTabSelected
    {
        get => _selectedDocumentTabIndex == 0;
        set
        {
            if (value)
            {
                SelectedDocumentTabIndex = 0;
            }
        }
    }

    /// <summary>
    /// サードパーティ通知タブが選択されているかどうかを取得します
    /// </summary>
    public bool IsThirdPartyNoticesTabSelected
    {
        get => _selectedDocumentTabIndex == 1;
        set
        {
            if (value)
            {
                SelectedDocumentTabIndex = 1;
            }
        }
    }

    /// <summary>
    /// 実行中アセンブリおよび <see cref="AppContext.BaseDirectory"/> を用いて初期化します
    /// </summary>
    /// <param name="toastService">コピー結果通知用のトーストサービス（任意）</param>
    public AboutDialogViewModel(IToastService? toastService = null)
        : this(
            AppContext.BaseDirectory,
            Assembly.GetEntryAssembly() ?? typeof(AboutDialogViewModel).Assembly,
            toastService,
            clipboardWriter: null)
    {
    }

    /// <summary>
    /// 単体テスト用に基準ディレクトリ・対象アセンブリ・クリップボード書込処理を差し替えて初期化します
    /// </summary>
    /// <param name="baseDirectory">ライセンスファイルを探索する基準ディレクトリ</param>
    /// <param name="targetAssembly">バージョン・コピーライト情報の取得元アセンブリ</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="clipboardWriter">クリップボード書き込みデリゲート（省略時は <see cref="Clipboard.SetText(string)"/>）</param>
    internal AboutDialogViewModel(
        string baseDirectory,
        Assembly? targetAssembly,
        IToastService? toastService,
        Func<string, bool>? clipboardWriter)
    {
        _toastService = toastService;
        _clipboardWriter = clipboardWriter;

        VersionDisplay = ResolveVersionDisplay(targetAssembly);
        RuntimeDisplay = RuntimeInformation.FrameworkDescription;
        OsDisplay = RuntimeInformation.OSDescription;
        CopyrightDisplay = ResolveCopyrightDisplay(targetAssembly);

        (LicenseText, IsLicenseFallback) = LoadDocumentOrFallback(
            baseDirectory,
            LicenseFileName,
            LicenseFallbackMessage);
        (ThirdPartyNoticesText, IsThirdPartyNoticesFallback) = LoadDocumentOrFallback(
            baseDirectory,
            ThirdPartyNoticesFileName,
            ThirdPartyNoticesFallbackMessage);
    }

    /// <summary>
    /// サポート・不具合報告用にクリップボードへコピーするバージョン情報テキストを生成します
    /// </summary>
    /// <returns>整形済みのバージョン・環境情報テキスト</returns>
    public string BuildVersionInfoCopyText()
    {
        return $"{AppName} {VersionDisplay}{Environment.NewLine}"
            + $"Runtime: {RuntimeDisplay}{Environment.NewLine}"
            + $"OS: {OsDisplay}";
    }

    /// <summary>
    /// バージョン情報をクリップボードへコピーし、結果をトースト通知します
    /// </summary>
    /// <returns>コピーに成功した場合は <see langword="true"/></returns>
    public bool TryCopyVersionInfo()
    {
        string text = BuildVersionInfoCopyText();
        bool copied = WriteToClipboard(text);
        if (copied)
        {
            _toastService?.ShowSuccess(CopySuccessMessage);
        }
        else
        {
            _toastService?.ShowError(CopyFailureMessage);
        }

        return copied;
    }

    /// <summary>
    /// アセンブリ属性から表示用バージョン文字列を解決します
    /// </summary>
    /// <param name="assembly">対象アセンブリ</param>
    /// <returns>表示用バージョン文字列</returns>
    internal static string ResolveVersionDisplay(Assembly? assembly)
    {
        if (assembly == null)
        {
            return "不明";
        }

        string? informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        return FormatVersionDisplay(informationalVersion, assembly.GetName().Version);
    }

    /// <summary>
    /// 情報バージョン文字列とフォールバックバージョンから表示用バージョン文字列を整形します
    /// </summary>
    /// <param name="informationalVersion"><see cref="AssemblyInformationalVersionAttribute.InformationalVersion"/> 値</param>
    /// <param name="fallbackVersion">フォールバック用のアセンブリバージョン</param>
    /// <returns>表示用バージョン文字列</returns>
    internal static string FormatVersionDisplay(string? informationalVersion, Version? fallbackVersion)
    {
        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            string trimmed = informationalVersion.Trim();
            int plusIndex = trimmed.IndexOf('+', StringComparison.Ordinal);
            if (plusIndex > 0 && plusIndex + 1 < trimmed.Length)
            {
                string semantic = trimmed[..plusIndex];
                string metadata = trimmed[(plusIndex + 1)..];
                string shortHash = metadata.Length > 7 ? metadata[..7] : metadata;
                return $"{semantic} ({shortHash})";
            }

            return trimmed;
        }

        return fallbackVersion != null ? fallbackVersion.ToString() : "不明";
    }

    /// <summary>
    /// アセンブリ属性からコピーライト表記を解決します
    /// </summary>
    /// <param name="assembly">対象アセンブリ</param>
    /// <returns>コピーライト表記</returns>
    internal static string ResolveCopyrightDisplay(Assembly? assembly)
    {
        string? copyright = assembly
            ?.GetCustomAttribute<AssemblyCopyrightAttribute>()
            ?.Copyright;
        return string.IsNullOrWhiteSpace(copyright)
            ? "© Audio Effector"
            : copyright.Trim();
    }

    /// <summary>
    /// 指定ディレクトリ配下のテキストファイルを UTF-8 で読み込み、不在・失敗時はフォールバックメッセージを返します
    /// </summary>
    /// <param name="baseDirectory">基準ディレクトリ</param>
    /// <param name="fileName">読み込むファイル名</param>
    /// <param name="fallbackMessage">ファイル不在・読込失敗時のフォールバック案内文</param>
    /// <returns>表示テキストおよびフォールバック有無のタプル</returns>
    internal static (string Text, bool IsFallback) LoadDocumentOrFallback(
        string? baseDirectory,
        string fileName,
        string fallbackMessage)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory) || string.IsNullOrWhiteSpace(fileName))
        {
            return (fallbackMessage, true);
        }

        try
        {
            string fullPath = Path.Combine(baseDirectory, fileName);
            if (!File.Exists(fullPath))
            {
                return (fallbackMessage, true);
            }

            string content = File.ReadAllText(fullPath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(content))
            {
                return (fallbackMessage, true);
            }

            return (content, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return (fallbackMessage, true);
        }
    }

    private bool WriteToClipboard(string text)
    {
        if (_clipboardWriter != null)
        {
            return _clipboardWriter(text);
        }

        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
