using System;
using System.Globalization;
using AudioEffector.Domain.ReadModels;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// タグクラウド上に表示する個別タグチップの ViewModel
/// </summary>
public sealed class TagCloudItemViewModel : ViewModelBase
{
    private bool _isSelected;

    /// <summary>
    /// 先頭 # を除いた正規化済みタグ名
    /// </summary>
    public string TagName { get; }

    /// <summary>
    /// 先頭 # 付きの表示用タグ名
    /// </summary>
    public string DisplayName => $"#{TagName}";

    /// <summary>
    /// 当該タグが付与されている楽曲数
    /// </summary>
    public int TrackCount { get; }

    /// <summary>
    /// タグ名と件数を組み合わせた表示用ラベル（例: #Chill (12)）
    /// </summary>
    public string ChipLabel => string.Format(CultureInfo.InvariantCulture, "#{0} ({1})", TagName, TrackCount);

    /// <summary>
    /// スマートミックス条件として現在選択されているかどうか
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>
    /// <see cref="TagCloudItemViewModel"/> を初期化します
    /// </summary>
    /// <param name="summary">タグ集計情報</param>
    /// <param name="isSelected">初期選択状態</param>
    public TagCloudItemViewModel(TagSummary summary, bool isSelected = false)
    {
        ArgumentNullException.ThrowIfNull(summary);
        TagName = summary.TagName;
        TrackCount = summary.TrackCount;
        _isSelected = isSelected;
    }
}
