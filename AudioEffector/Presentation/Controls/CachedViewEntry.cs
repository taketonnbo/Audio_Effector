using System.Windows;
using System.Windows.Markup;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Controls;

/// <summary>
/// <see cref="CachedViewHost"/> における 1 つの <see cref="ViewType"/> と生成テンプレート・キャッシュキーの対応定義です。
/// </summary>
[ContentProperty(nameof(Template))]
public class CachedViewEntry
{
    /// <summary>
    /// 対象の画面種別を取得または設定します。
    /// </summary>
    public ViewType ViewType { get; set; }

    /// <summary>
    /// 複数 <see cref="ViewType"/> 間で同一 View インスタンスを共有するためのキャッシュキーを取得または設定します。
    /// 未指定の場合は <see cref="ViewType"/> 名が使用されます。
    /// </summary>
    public string? CacheKey { get; set; }

    /// <summary>
    /// 初回表示時に View インスタンスを生成するための <see cref="DataTemplate"/> を取得または設定します。
    /// </summary>
    public DataTemplate? Template { get; set; }

    /// <summary>
    /// キャッシュ辞書で使用する一意キーを解決します。
    /// </summary>
    /// <returns>キャッシュキー文字列</returns>
    internal string ResolveCacheKey()
    {
        return string.IsNullOrWhiteSpace(CacheKey) ? ViewType.ToString() : CacheKey;
    }
}
