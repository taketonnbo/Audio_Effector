namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 演奏中楽曲の再生位置シーク要求（絶対時間位置または割合指定）を表す不変リクエストモデルです（UC-PLY-06）。
/// </summary>
/// <param name="Position">シーク先の絶対時間位置（<see cref="Ratio"/> 指定時は省略可）。</param>
/// <param name="Ratio">シーク先の再生位置割合（0.0〜1.0、<see cref="Position"/> 指定時は省略可）。</param>
public sealed record SeekRequest(
    TimeSpan? Position = null,
    double? Ratio = null)
{
    /// <summary>
    /// 絶対時間位置を指定するシーク要求を生成します。
    /// </summary>
    /// <param name="position">シーク先の絶対時間位置。</param>
    /// <returns>生成された <see cref="SeekRequest"/>。</returns>
    public static SeekRequest FromPosition(TimeSpan position)
        => new(Position: position);

    /// <summary>
    /// 再生位置の割合（0.0〜1.0）を指定するシーク要求を生成します。
    /// </summary>
    /// <param name="ratio">シーク先位置の割合（0.0〜1.0）。</param>
    /// <returns>生成された <see cref="SeekRequest"/>。</returns>
    public static SeekRequest FromRatio(double ratio)
        => new(Ratio: ratio);
}
