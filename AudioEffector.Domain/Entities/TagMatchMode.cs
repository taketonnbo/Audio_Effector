namespace AudioEffector.Domain.Entities;

/// <summary>
/// スマートミックス生成時の複数タグに対する一致判定モードを表します
/// </summary>
public enum TagMatchMode
{
    /// <summary>
    /// 選択されたすべてのタグが付与されている楽曲のみ一致させる（AND 条件）
    /// </summary>
    And = 0,

    /// <summary>
    /// 選択されたいずれかのタグが付与されている楽曲を一致させる（OR 条件）
    /// </summary>
    Or = 1,
}
