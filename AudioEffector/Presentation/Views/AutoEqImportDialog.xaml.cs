using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Presentation.Services;
using Microsoft.Win32;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// AutoEQ（Equalizer APO 形式）プロファイルのテキスト読込・10 バンド変換プレビューおよび取り込みを行うダイアログ
/// </summary>
public partial class AutoEqImportDialog : Window
{
    /// <summary>
    /// 確定されたプリセット名
    /// </summary>
    public string PresetName => PresetNameTextBox.Text.Trim();

    /// <summary>
    /// 確定された AutoEQ プロファイルテキスト
    /// </summary>
    public string ProfileText => ProfileTextBox.Text;

    /// <summary>
    /// 現在表示中のインラインエラーメッセージ（エラーなしの場合は空文字）
    /// </summary>
    public string ErrorMessage { get; private set; } = string.Empty;

    /// <summary>
    /// インラインエラーバナーが表示されているかどうか
    /// </summary>
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    /// <summary>
    /// AutoEqImportDialog の新しいインスタンスを初期化します
    /// </summary>
    public AutoEqImportDialog()
    {
        InitializeComponent();
        WindowThemeHelper.EnableTitleBarTheme(this);
        PresetNameTextBox.Text = $"AutoEQ {DateTime.Now:MM-dd HH:mm}";
    }

    private void OnBrowseFileClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "AutoEQ プロファイル (.txt) を選択",
            Filter = "AutoEQ / テキストファイル (*.txt)|*.txt|すべてのファイル (*.*)|*.*"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        TryLoadProfileFile(dialog.FileName);
    }

    /// <summary>
    /// 指定された AutoEQ テキストファイルを読み込み、失敗時はインラインエラーバナーを表示します。
    /// </summary>
    /// <param name="filePath">読み込むファイルパス</param>
    /// <returns>読み込みに成功した場合は true</returns>
    internal bool TryLoadProfileFile(string filePath)
    {
        ClearInlineError();

        try
        {
            const long maxAutoEqFileBytes = 1 * 1024 * 1024;
            var fileInfo = new FileInfo(filePath);
            if (fileInfo.Length > maxAutoEqFileBytes)
            {
                ShowInlineError("ファイルサイズが大きすぎます（上限 1MB）。AutoEQ テキストファイルを選択してください。");
                return false;
            }

            ProfileTextBox.Text = File.ReadAllText(filePath);
            string fileNameWithoutExt = Path.GetFileNameWithoutExtension(filePath);
            if (!string.IsNullOrWhiteSpace(fileNameWithoutExt))
            {
                PresetNameTextBox.Text = fileNameWithoutExt;
            }

            return true;
        }
        catch (Exception)
        {
            ShowInlineError("ファイルの読み込みに失敗しました。");
            return false;
        }
    }

    private void OnPresetNameTextChanged(object sender, TextChangedEventArgs e)
    {
        ClearInlineError();
    }

    private void OnProfileTextChanged(object sender, TextChangedEventArgs e)
    {
        ClearInlineError();
        UpdatePreview();
    }

    private void ShowInlineError(string message)
    {
        ErrorMessage = message;
        ErrorBannerTextBlock.Text = $"⚠️ {message}";
        ErrorBannerBorder.Visibility = Visibility.Visible;
    }

    private void ClearInlineError()
    {
        if (ErrorBannerBorder == null || ErrorBannerTextBlock == null)
        {
            return;
        }

        if (string.IsNullOrEmpty(ErrorMessage) && ErrorBannerBorder.Visibility == Visibility.Collapsed)
        {
            return;
        }

        ErrorMessage = string.Empty;
        ErrorBannerTextBlock.Text = string.Empty;
        ErrorBannerBorder.Visibility = Visibility.Collapsed;
    }

    private void UpdatePreview()
    {
        var result = AutoEqProfileParser.Parse(ProfileTextBox.Text, PresetNameTextBox.Text);
        if (!result.IsSuccess || result.Value == null)
        {
            PreviewStatusTextBlock.Text = result.ErrorMessage ?? "解析できませんでした。";
            PreviewBandsTextBlock.Text = string.Empty;
            ImportApplyButton.IsEnabled = false;
            return;
        }

        AutoEqParseResult parsed = result.Value;
        string preampText = parsed.PreampDb.HasValue
            ? $" / Preamp: {parsed.PreampDb.Value:+0.0;-0.0;0.0} dB"
            : string.Empty;
        PreviewStatusTextBlock.Text = $"検出形式: {parsed.SourceFormat}（{parsed.ParsedFilterCount} 項目）{preampText}";

        string[] bandLabels = ["31", "62", "125", "250", "500", "1k", "2k", "4k", "8k", "16k"];
        string bandSummary = string.Join("  ", parsed.Preset.Bands.Select((b, idx) =>
        {
            string label = idx < bandLabels.Length ? bandLabels[idx] : $"{b.CenterFrequency:0}";
            return $"{label}:{b.Gain.Value:+0.0;-0.0;0.0}";
        }));
        PreviewBandsTextBlock.Text = bandSummary;
        ImportApplyButton.IsEnabled = true;
    }

    /// <summary>
    /// 現在の入力内容を検証し、解析失敗時はインラインエラーバナーを表示します。
    /// </summary>
    /// <returns>検証に成功した場合は true</returns>
    internal bool TryValidateForApply()
    {
        var result = AutoEqProfileParser.Parse(ProfileTextBox.Text, PresetNameTextBox.Text);
        if (!result.IsSuccess)
        {
            ShowInlineError(result.ErrorMessage ?? "プロファイルの解析に失敗しました。");
            return false;
        }

        ClearInlineError();
        return true;
    }

    private void OnImportApplyClick(object sender, RoutedEventArgs e)
    {
        if (!TryValidateForApply())
        {
            return;
        }

        DialogResult = true;
    }
}
