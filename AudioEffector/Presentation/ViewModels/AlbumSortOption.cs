namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// 「アルバム一覧」ビューのソート選択肢を表すレコード
/// </summary>
public record AlbumSortOption
{
    /// <summary>
    /// ソート処理で使用する内部キー（Artist / Album / ReleaseYear / TrackCount / TotalDuration / AudioQuality / DataSize）
    /// </summary>
    public string Key { get; }

    /// <summary>
    /// UIに表示する日本語ラベル
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// AlbumSortOptionを初期化します
    /// </summary>
    /// <param name="key">ソート処理で使用する内部キー</param>
    /// <param name="displayName">UIに表示する日本語ラベル</param>
    public AlbumSortOption(string key, string displayName)
    {
        Key = key;
        DisplayName = displayName;
    }
}
