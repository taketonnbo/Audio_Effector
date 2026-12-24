using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using AudioEffector.Presentation.Services;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// 出力デバイス・スマートタグ・ジャンルごとのイコライザープリセット自動切替ルールを編集するダイアログ
/// </summary>
public partial class EqualizerAutoSwitchSettingsDialog : Window
{
    private const string UNSET_LABEL = "（未設定）";

    private readonly ObservableCollection<AutoSwitchMappingRow> _tagRows = [];
    private readonly ObservableCollection<AutoSwitchMappingRow> _genreRows = [];
    private readonly ObservableCollection<AutoSwitchMappingRow> _deviceRows = [];

    /// <summary>
    /// 編集後のスマートタグ → プリセット名マッピング
    /// </summary>
    public Dictionary<string, string> TagMappings { get; private set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 編集後のジャンル → プリセット名マッピング
    /// </summary>
    public Dictionary<string, string> GenreMappings { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 編集後の出力デバイス → プリセット名マッピング
    /// </summary>
    public Dictionary<string, string> DeviceMappings { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// <see cref="EqualizerAutoSwitchSettingsDialog"/> の新しいインスタンスを初期化します
    /// </summary>
    /// <param name="availablePresetNames">選択可能なプリセット名一覧</param>
    /// <param name="knownTags">登録済みスマートタグ一覧</param>
    /// <param name="knownGenres">ライブラリ内ジャンル一覧</param>
    /// <param name="knownDevices">検出済み出力デバイス名一覧</param>
    /// <param name="currentTagMappings">現在のタグマッピング</param>
    /// <param name="currentGenreMappings">現在のジャンルマッピング</param>
    /// <param name="currentDeviceMappings">現在の出力デバイスマッピング</param>
    public EqualizerAutoSwitchSettingsDialog(
        IEnumerable<string> availablePresetNames,
        IEnumerable<string> knownTags,
        IEnumerable<string> knownGenres,
        IEnumerable<string> knownDevices,
        IReadOnlyDictionary<string, string> currentTagMappings,
        IReadOnlyDictionary<string, string> currentGenreMappings,
        IReadOnlyDictionary<string, string> currentDeviceMappings)
    {
        InitializeComponent();
        WindowThemeHelper.EnableTitleBarTheme(this);

        var presetChoices = new List<string> { UNSET_LABEL };
        presetChoices.AddRange(availablePresetNames.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase));

        PopulateRows(_tagRows, knownTags, currentTagMappings, presetChoices, StringComparer.Ordinal);
        PopulateRows(_genreRows, knownGenres, currentGenreMappings, presetChoices, StringComparer.OrdinalIgnoreCase);
        PopulateRows(_deviceRows, knownDevices, currentDeviceMappings, presetChoices, StringComparer.OrdinalIgnoreCase);

        TagMappingsGrid.ItemsSource = _tagRows;
        GenreMappingsGrid.ItemsSource = _genreRows;
        DeviceMappingsGrid.ItemsSource = _deviceRows;
    }

    private static void PopulateRows(
        ObservableCollection<AutoSwitchMappingRow> target,
        IEnumerable<string> discoveredKeys,
        IReadOnlyDictionary<string, string> currentMappings,
        IReadOnlyList<string> presetChoices,
        StringComparer keyComparer)
    {
        var allKeys = new SortedSet<string>(keyComparer);
        foreach (string key in discoveredKeys)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                allKeys.Add(key.Trim());
            }
        }

        foreach (string key in currentMappings.Keys)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                allKeys.Add(key.Trim());
            }
        }

        foreach (string key in allKeys)
        {
            string selected = currentMappings.TryGetValue(key, out string? mapped) &&
                              presetChoices.Contains(mapped, StringComparer.OrdinalIgnoreCase)
                ? presetChoices.First(p => string.Equals(p, mapped, StringComparison.OrdinalIgnoreCase))
                : UNSET_LABEL;
            target.Add(new AutoSwitchMappingRow(key, selected, presetChoices));
        }
    }

    private static Dictionary<string, string> BuildDictionary(
        IEnumerable<AutoSwitchMappingRow> rows,
        StringComparer keyComparer)
    {
        var dict = new Dictionary<string, string>(keyComparer);
        foreach (var row in rows)
        {
            if (!string.IsNullOrWhiteSpace(row.TargetKey) &&
                !string.IsNullOrWhiteSpace(row.SelectedPresetName) &&
                !string.Equals(row.SelectedPresetName, UNSET_LABEL, StringComparison.Ordinal))
            {
                dict[row.TargetKey] = row.SelectedPresetName;
            }
        }

        return dict;
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        TagMappings = BuildDictionary(_tagRows, StringComparer.Ordinal);
        GenreMappings = BuildDictionary(_genreRows, StringComparer.OrdinalIgnoreCase);
        DeviceMappings = BuildDictionary(_deviceRows, StringComparer.OrdinalIgnoreCase);
        DialogResult = true;
    }
}

/// <summary>
/// 自動切替ルール設定グリッドの 1 行を表す表示モデル
/// </summary>
public sealed class AutoSwitchMappingRow
{
    /// <summary>対象キー（タグ名・ジャンル名・出力デバイス名）</summary>
    public string TargetKey { get; }

    /// <summary>選択中のプリセット名（未設定時は「（未設定）」）</summary>
    public string SelectedPresetName { get; set; }

    /// <summary>ドロップダウン候補一覧</summary>
    public IReadOnlyList<string> AvailablePresets { get; }

    /// <summary>
    /// <see cref="AutoSwitchMappingRow"/> を初期化します
    /// </summary>
    /// <param name="targetKey">対象キー</param>
    /// <param name="selectedPresetName">初期選択プリセット名</param>
    /// <param name="availablePresets">候補プリセット名一覧</param>
    public AutoSwitchMappingRow(string targetKey, string selectedPresetName, IReadOnlyList<string> availablePresets)
    {
        TargetKey = targetKey;
        SelectedPresetName = selectedPresetName;
        AvailablePresets = availablePresets;
    }
}
