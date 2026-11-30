using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Application.ApplicationServices;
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
    /// AutoEqImportDialog の新しいインスタンスを初期化します
    /// </summary>
    public AutoEqImportDialog()
    {
        InitializeComponent();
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

        try
        {
            const long maxAutoEqFileBytes = 1 * 1024 * 1024;
            var fileInfo = new FileInfo(dialog.FileName);
            if (fileInfo.Length > maxAutoEqFileBytes)
            {
                MessageBox.Show(this, "ファイルサイズが大きすぎます（上限 1MB）。AutoEQ テキストファイルを選択してください。", "読込エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            ProfileTextBox.Text = File.ReadAllText(dialog.FileName);
            string fileNameWithoutExt = Path.GetFileNameWithoutExtension(dialog.FileName);
            if (!string.IsNullOrWhiteSpace(fileNameWithoutExt))
            {
                PresetNameTextBox.Text = fileNameWithoutExt;
            }
        }
        catch (Exception)
        {
            MessageBox.Show(this, "ファイルの読み込みに失敗しました。", "読込エラー", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnProfileTextChanged(object sender, TextChangedEventArgs e)
    {
        UpdatePreview();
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

    private void OnImportApplyClick(object sender, RoutedEventArgs e)
    {
        var result = AutoEqProfileParser.Parse(ProfileTextBox.Text, PresetNameTextBox.Text);
        if (!result.IsSuccess)
        {
            MessageBox.Show(this, result.ErrorMessage ?? "プロファイルの解析に失敗しました。", "入力エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        DialogResult = true;
    }
}
