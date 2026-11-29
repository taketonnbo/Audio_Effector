namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// タグ追加・削除操作の適用対象スコープを表します
/// </summary>
public enum TagEditScope
{
    /// <summary>
    /// 対象楽曲単体のみに適用する
    /// </summary>
    Track = 0,

    /// <summary>
    /// 対象楽曲が所属するアルバムの全収録曲に一括適用する
    /// </summary>
    Album = 1,
}
