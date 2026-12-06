using System;

namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// LRC 歌詞自動生成に関する不変の設定値オブジェクト
/// </summary>
public sealed record LrcGenerationSettings
{
    /// <summary>
    /// LRC 自動生成のデフォルトオフセット設定の下限値（秒）
    /// </summary>
    public const double MinDefaultOffsetSeconds = -10.0;

    /// <summary>
    /// LRC 自動生成のデフォルトオフセット設定の上限値（秒）
    /// </summary>
    public const double MaxDefaultOffsetSeconds = 10.0;

    /// <summary>
    /// 既定値で構成された共有インスタンス
    /// </summary>
    public static LrcGenerationSettings Default { get; } = new();

    private readonly double _defaultOffsetSeconds;

    /// <summary>
    /// LRC 自動生成機能の著作権・利用ガイドラインを確認・承諾済みかどうか
    /// </summary>
    public bool HasAcceptedCopyrightGuideline { get; init; }

    /// <summary>
    /// LRC 自動生成（歌詞作成）完了時に初期適用する全体オフセットのデフォルト値（秒、有効範囲: -10.0〜+10.0）
    /// </summary>
    public double DefaultOffsetSeconds
    {
        get => _defaultOffsetSeconds;
        init => _defaultOffsetSeconds = NormalizeDefaultOffsetSeconds(value);
    }

    /// <summary>
    /// 著作権・利用ガイドライン承諾状態を更新した新しい <see cref="LrcGenerationSettings"/> を返します
    /// </summary>
    /// <param name="accepted">承諾済みの場合は true</param>
    /// <returns>更新された <see cref="LrcGenerationSettings"/></returns>
    public LrcGenerationSettings WithHasAcceptedCopyrightGuideline(bool accepted) =>
        this with { HasAcceptedCopyrightGuideline = accepted };

    /// <summary>
    /// デフォルトオフセット値を更新した新しい <see cref="LrcGenerationSettings"/> を返します
    /// </summary>
    /// <param name="offsetSeconds">新しいオフセット秒数（-10.0〜+10.0）</param>
    /// <returns>更新された <see cref="LrcGenerationSettings"/></returns>
    public LrcGenerationSettings WithDefaultOffsetSeconds(double offsetSeconds) =>
        this with { DefaultOffsetSeconds = offsetSeconds };

    /// <summary>
    /// LRC デフォルトオフセット値を有効範囲（-10.0〜+10.0 秒、小数点第 2 位丸め）へ安全に正規化します
    /// </summary>
    /// <param name="value">正規化対象のオフセット秒数</param>
    /// <returns>正規化済みのオフセット秒数（NaN / Infinity は 0.0）</returns>
    public static double NormalizeDefaultOffsetSeconds(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return 0.0;
        }

        double clamped = Math.Clamp(value, MinDefaultOffsetSeconds, MaxDefaultOffsetSeconds);
        double rounded = Math.Round(clamped, 2, MidpointRounding.AwayFromZero);
        return rounded == 0.0 ? 0.0 : rounded;
    }
}
