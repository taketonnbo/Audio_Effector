using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// 楽曲の基本メタデータ・音質詳細・ファイル情報をテーマ準拠で表示し、パスコピーおよびエクスプローラー表示を提供する専用ダイアログ
/// </summary>
public partial class TrackPropertiesDialog : Window
{
    private const string EmptyFallback = "-";
    private const string StandardQualityLabel = "標準";

    private static readonly SolidColorBrush HiResBadgeBrush = CreateFrozenBrush(0xD6, 0x9E, 0x2E);
    private static readonly SolidColorBrush ErrorFeedbackBrush = CreateFrozenBrush(0xE5, 0x3E, 0x3E);

    private readonly IToastService? _toastService;
    private readonly Func<string, bool> _fileExistsChecker;
    private readonly Func<string, long?> _fileSizeResolver;
    private readonly Func<string, bool>? _clipboardWriter;
    private readonly Func<string, bool>? _fileLocationOpener;
    private readonly string _filePath;

    /// <summary>
    /// 表示対象の楽曲エンティティを取得します
    /// </summary>
    public Track Track { get; }

    /// <summary>
    /// 指定された楽曲と任意のトースト通知サービスでプロパティダイアログを初期化します
    /// </summary>
    /// <param name="track">表示対象の楽曲</param>
    /// <param name="toastService">操作完了フィードバック用のトースト通知サービス（任意）</param>
    public TrackPropertiesDialog(Track track, IToastService? toastService = null)
        : this(
            track,
            toastService,
            fileExistsChecker: null,
            fileSizeResolver: null,
            clipboardWriter: null,
            fileLocationOpener: null)
    {
    }

    /// <summary>
    /// 単体テスト用にファイル存在確認・サイズ解決・クリップボード・エクスプローラー起動処理を差し替えて初期化します
    /// </summary>
    /// <param name="track">表示対象の楽曲</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="fileExistsChecker">ファイル存在確認デリゲート（省略時は <see cref="File.Exists(string?)"/>）</param>
    /// <param name="fileSizeResolver">実ファイルサイズ解決デリゲート（省略時は <see cref="FileInfo.Length"/>）</param>
    /// <param name="clipboardWriter">クリップボード書き込みデリゲート（省略時は <see cref="Clipboard.SetText(string)"/>）</param>
    /// <param name="fileLocationOpener">ファイルの場所を開くデリゲート（省略時は explorer.exe 起動）</param>
    internal TrackPropertiesDialog(
        Track track,
        IToastService? toastService,
        Func<string, bool>? fileExistsChecker,
        Func<string, long?>? fileSizeResolver,
        Func<string, bool>? clipboardWriter,
        Func<string, bool>? fileLocationOpener)
    {
        Track = track ?? throw new ArgumentNullException(nameof(track));
        _toastService = toastService;
        _fileExistsChecker = fileExistsChecker ?? File.Exists;
        _fileSizeResolver = fileSizeResolver ?? ResolveFileSizeFromDisk;
        _clipboardWriter = clipboardWriter;
        _fileLocationOpener = fileLocationOpener;
        _filePath = track.FilePath.Value;

        InitializeComponent();
        WindowThemeHelper.EnableTitleBarTheme(this);

        PopulateTrackProperties();
        Loaded += TrackPropertiesDialog_Loaded;
    }

    private void TrackPropertiesDialog_Loaded(object sender, RoutedEventArgs e)
    {
        _ = CloseButton.Focus();
        Keyboard.Focus(CloseButton);
    }

    private void PopulateTrackProperties()
    {
        string titleText = FormatTextOrFallback(Track.Title);
        string artistText = FormatTextOrFallback(Track.Artist);

        string qualityLabel = TrackDisplayFormatter.FormatQualityLabel(Track);
        HeaderTitleTextBlock.Text = titleText;
        HeaderArtistTextBlock.Text = artistText;
        ApplyQualityBadge(qualityLabel);

        // 基本メタデータ
        TitleValueTextBlock.Text = titleText;
        ArtistValueTextBlock.Text = artistText;
        AlbumValueTextBlock.Text = FormatTextOrFallback(Track.Album);
        GenreValueTextBlock.Text = FormatTextOrFallback(Track.Genre);
        YearValueTextBlock.Text = FormatPositiveUintOrFallback(Track.Year);
        TrackNumberValueTextBlock.Text = FormatPositiveUintOrFallback(Track.TrackNumber);
        DurationValueTextBlock.Text = FormatDurationOrFallback(Track.Duration);

        // 音質・フォーマット情報
        FormatValueTextBlock.Text = FormatTextOrFallback(Track.Format);
        QualityLabelValueTextBlock.Text = string.IsNullOrWhiteSpace(qualityLabel)
            ? StandardQualityLabel
            : qualityLabel;
        SampleRateValueTextBlock.Text = FormatSampleRate(Track.SampleRate);
        BitsPerSampleValueTextBlock.Text = FormatBitsPerSample(Track.BitsPerSample);
        BitrateValueTextBlock.Text = FormatBitrate(Track.Bitrate);

        // ファイル情報
        bool hasFilePath = !string.IsNullOrWhiteSpace(_filePath);
        bool fileExists = Track.IsAvailable && hasFilePath && SafeCheckFileExists(_filePath);

        long? resolvedFileSize = ResolveEffectiveFileSize(fileExists);
        FileSizeValueTextBlock.Text = FormatFileSize(resolvedFileSize);
        FilePathTextBox.Text = hasFilePath ? _filePath : EmptyFallback;

        CopyPathButton.IsEnabled = hasFilePath;
        UpdateOpenLocationButtonState(fileExists);
    }

    private void ApplyQualityBadge(string qualityLabel)
    {
        if (string.IsNullOrWhiteSpace(qualityLabel))
        {
            QualityBadgeBorder.Visibility = Visibility.Collapsed;
            QualityBadgeTextBlock.Text = string.Empty;
            return;
        }

        QualityBadgeBorder.Visibility = Visibility.Visible;
        QualityBadgeTextBlock.Text = qualityLabel;

        if (string.Equals(qualityLabel, "Hi-Res", StringComparison.OrdinalIgnoreCase))
        {
            QualityBadgeBorder.BorderBrush = HiResBadgeBrush;
            QualityBadgeTextBlock.Foreground = HiResBadgeBrush;
        }
        else
        {
            QualityBadgeBorder.SetResourceReference(Border.BorderBrushProperty, "NeonCyanBrush");
            QualityBadgeTextBlock.SetResourceReference(TextBlock.ForegroundProperty, "NeonCyanBrush");
        }
    }

    private long? ResolveEffectiveFileSize(bool fileExists)
    {
        if (fileExists)
        {
            long? diskSize = _fileSizeResolver(_filePath);
            if (diskSize.HasValue && diskSize.Value >= 0)
            {
                return diskSize.Value;
            }
        }

        if (Track.FileSizeBytes.HasValue && Track.FileSizeBytes.Value >= 0)
        {
            return Track.FileSizeBytes.Value;
        }

        return null;
    }

    private void UpdateOpenLocationButtonState(bool fileExists)
    {
        bool canOpen = Track.IsAvailable && fileExists;
        OpenLocationButton.IsEnabled = canOpen;
        OpenLocationButton.ToolTip = canOpen
            ? "エクスプローラーでファイルの保存場所を開きます"
            : !Track.IsAvailable
                ? "オフライン楽曲のため場所を開けません"
                : "ファイルが見つからないため場所を開けません";
    }

    private void CopyPathButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_filePath))
        {
            return;
        }

        bool copied = TryCopyToClipboard(_filePath);
        if (copied)
        {
            ShowFeedback("ファイルパスをクリップボードにコピーしました", isError: false);
            _toastService?.ShowSuccess("ファイルパスをクリップボードにコピーしました");
        }
        else
        {
            ShowFeedback("ファイルパスのコピーに失敗しました", isError: true);
            _toastService?.ShowError("ファイルパスのコピーに失敗しました");
        }
    }

    private void OpenLocationButton_Click(object sender, RoutedEventArgs e)
    {
        if (!Track.IsAvailable || string.IsNullOrWhiteSpace(_filePath) || !SafeCheckFileExists(_filePath))
        {
            UpdateOpenLocationButtonState(fileExists: false);
            string message = !Track.IsAvailable
                ? "オフライン楽曲のためファイルの場所を開けません"
                : "指定されたファイルが見つかりません";
            ShowFeedback(message, isError: true);
            _toastService?.ShowWarning(message);
            return;
        }

        bool opened = TryOpenFileLocation(_filePath);
        if (!opened)
        {
            ShowFeedback("ファイルの場所を開けませんでした", isError: true);
            _toastService?.ShowError("ファイルの場所を開けませんでした");
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        TryCloseDialog();
    }

    private void ShowFeedback(string message, bool isError)
    {
        ActionFeedbackTextBlock.Text = message;
        ActionFeedbackTextBlock.Visibility = Visibility.Visible;

        if (isError)
        {
            ActionFeedbackTextBlock.Foreground = ErrorFeedbackBrush;
        }
        else
        {
            ActionFeedbackTextBlock.SetResourceReference(TextBlock.ForegroundProperty, "NeonCyanBrush");
        }
    }

    private bool SafeCheckFileExists(string path)
    {
        try
        {
            return _fileExistsChecker(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    private bool TryCopyToClipboard(string text)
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

    private bool TryOpenFileLocation(string path)
    {
        if (_fileLocationOpener != null)
        {
            return _fileLocationOpener(path);
        }

        try
        {
            using Process? process = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")
            {
                UseShellExecute = true
            });
            return process != null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return false;
        }
    }

    private void TryCloseDialog()
    {
        if (ComponentDispatcher.IsThreadModal)
        {
            DialogResult = true;
        }
        else
        {
            Close();
        }
    }

    private static long? ResolveFileSizeFromDisk(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// 文字列が空または空白の場合にフォールバック文字列を返します
    /// </summary>
    /// <param name="value">フォーマット対象の文字列</param>
    /// <returns>トリム済み文字列、または未設定時のフォールバック文字列</returns>
    internal static string FormatTextOrFallback(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? EmptyFallback : value.Trim();
    }

    /// <summary>
    /// 正の整数を文字列化し、0 以下の場合はフォールバック文字列を返します
    /// </summary>
    /// <param name="value">フォーマット対象の数値</param>
    /// <returns>数値の文字列表現、または 0 時のフォールバック文字列</returns>
    internal static string FormatPositiveUintOrFallback(uint value)
    {
        return value > 0 ? value.ToString(CultureInfo.InvariantCulture) : EmptyFallback;
    }

    /// <summary>
    /// 再生時間をフォーマットし、0 以下の場合はフォールバック文字列を返します
    /// </summary>
    /// <param name="duration">再生時間</param>
    /// <returns>フォーマット済み再生時間文字列、または 0 以下時のフォールバック文字列</returns>
    internal static string FormatDurationOrFallback(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return EmptyFallback;
        }

        return duration.TotalHours >= 1
            ? duration.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : duration.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// サンプルレート（Hz）を読みやすい単位表記（kHz / MHz）へフォーマットします
    /// </summary>
    /// <param name="sampleRateHz">サンプリング周波数（Hz）</param>
    /// <returns>単位付きサンプルレート文字列、または 0 以下時のフォールバック文字列</returns>
    internal static string FormatSampleRate(int sampleRateHz)
    {
        if (sampleRateHz <= 0)
        {
            return EmptyFallback;
        }

        if (sampleRateHz >= 1_000_000)
        {
            string mhz = (sampleRateHz / 1_000_000.0).ToString("F2", CultureInfo.InvariantCulture);
            return $"{mhz} MHz ({sampleRateHz.ToString("N0", CultureInfo.InvariantCulture)} Hz)";
        }

        string khz = (sampleRateHz / 1000.0).ToString("F1", CultureInfo.InvariantCulture);
        return $"{khz} kHz ({sampleRateHz.ToString("N0", CultureInfo.InvariantCulture)} Hz)";
    }

    /// <summary>
    /// 量子化ビット数を読みやすい単位表記へフォーマットします
    /// </summary>
    /// <param name="bitsPerSample">量子化ビット数（bit）</param>
    /// <returns>単位付き量子化ビット数文字列、または 0 以下時のフォールバック文字列</returns>
    internal static string FormatBitsPerSample(int bitsPerSample)
    {
        return bitsPerSample > 0
            ? $"{bitsPerSample.ToString(CultureInfo.InvariantCulture)} bit"
            : EmptyFallback;
    }

    /// <summary>
    /// ビットレート（kbps）を読みやすい単位表記へフォーマットします
    /// </summary>
    /// <param name="bitrateKbps">ビットレート（kbps）</param>
    /// <returns>単位付きビットレート文字列、または 0 以下時のフォールバック文字列</returns>
    internal static string FormatBitrate(int bitrateKbps)
    {
        return bitrateKbps > 0
            ? $"{bitrateKbps.ToString("N0", CultureInfo.InvariantCulture)} kbps"
            : EmptyFallback;
    }

    /// <summary>
    /// ファイルサイズ（バイト）を読みやすい単位表記（B / KB / MB / GB）へフォーマットします
    /// </summary>
    /// <param name="fileSizeBytes">ファイルサイズ（バイト）</param>
    /// <returns>単位付きファイルサイズ文字列、または不明・負値時のフォールバック文字列</returns>
    internal static string FormatFileSize(long? fileSizeBytes)
    {
        if (!fileSizeBytes.HasValue || fileSizeBytes.Value < 0)
        {
            return EmptyFallback;
        }

        long bytes = fileSizeBytes.Value;
        const double Kb = 1024.0;
        const double Mb = 1024.0 * 1024.0;
        const double Gb = 1024.0 * 1024.0 * 1024.0;

        if (bytes < 1024)
        {
            return $"{bytes.ToString("N0", CultureInfo.InvariantCulture)} B";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{(bytes / Kb).ToString("F1", CultureInfo.InvariantCulture)} KB ({bytes.ToString("N0", CultureInfo.InvariantCulture)} B)";
        }

        if (bytes < 1024L * 1024 * 1024)
        {
            return $"{(bytes / Mb).ToString("F2", CultureInfo.InvariantCulture)} MB ({bytes.ToString("N0", CultureInfo.InvariantCulture)} B)";
        }

        return $"{(bytes / Gb).ToString("F2", CultureInfo.InvariantCulture)} GB ({bytes.ToString("N0", CultureInfo.InvariantCulture)} B)";
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
