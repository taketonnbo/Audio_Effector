using System.Collections.Generic;
using System.Linq;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// スマートミックス生成時のプレイリスト名組み立てなど、純粋な整形ロジックを提供する補助ヘルパー
/// </summary>
public static class SmartTagsMixHelper
{
    /// <summary>
    /// 選択中タグと一致モードから、スマートミックス用の再生リスト名を生成します
    /// （単一: #Chill / AND: #Chill &amp; #Night / OR: #Chill | #Night）
    /// </summary>
    /// <param name="selectedTags">選択されているタグ名一覧</param>
    /// <param name="matchMode">複数タグの一致判定モード</param>
    /// <returns>記号付き再生リスト名（タグ未選択時は空文字列）</returns>
    public static string BuildSmartMixPlaylistName(
        IEnumerable<string>? selectedTags,
        TagMatchMode matchMode)
    {
        if (selectedTags == null)
        {
            return string.Empty;
        }

        var normalizedTags = new List<TagName>();
        var seen = new HashSet<TagName>();
        foreach (string rawTag in selectedTags)
        {
            if (TagName.TryParse(rawTag, out TagName parsed) && seen.Add(parsed))
            {
                normalizedTags.Add(parsed);
            }
        }

        if (normalizedTags.Count == 0)
        {
            return string.Empty;
        }

        if (normalizedTags.Count == 1)
        {
            return $"#{normalizedTags[0].Value}";
        }

        string separator = matchMode == TagMatchMode.And ? " & " : " | ";
        return string.Join(separator, normalizedTags.Select(tag => $"#{tag.Value}"));
    }
}
