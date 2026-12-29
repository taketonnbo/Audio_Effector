using System;
using AudioEffector.Domain.Enums;

namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// シャッフル再生のカスタマイズ設定を保持する不変の値オブジェクト
/// </summary>
public sealed record ShuffleSettings
{
    /// <summary>各カスタマイズパラメータの下限値</summary>
    public const double MinParameterValue = -1.0;

    /// <summary>各カスタマイズパラメータの上限値</summary>
    public const double MaxParameterValue = 1.0;

    /// <summary>
    /// 既定値（一巡保証モードかつ全パラメータ 0.0）を表す共有インスタンス
    /// </summary>
    public static ShuffleSettings Default { get; } = new();

    private readonly ShuffleMode _mode = ShuffleMode.FullCycle;
    private readonly double _artistAffinity;
    private readonly double _albumAffinity;
    private readonly double _yearAffinity;
    private readonly double _playCountBalance;

    /// <summary>
    /// シャッフル再生の選曲モード（既定: <see cref="ShuffleMode.FullCycle"/>、未定義値は既定値へフォールバック）
    /// </summary>
    public ShuffleMode Mode
    {
        get => _mode;
        init => _mode = Enum.IsDefined(value) ? value : ShuffleMode.FullCycle;
    }

    /// <summary>
    /// アーティストの連続性・分散パラメータ（-1.0: 強く分散 / 0.0: 均等 / +1.0: まとまりやすい）
    /// </summary>
    public double ArtistAffinity
    {
        get => _artistAffinity;
        init => _artistAffinity = NormalizeParameter(value);
    }

    /// <summary>
    /// アルバムの連続性・分散パラメータ（-1.0: 強く分散 / 0.0: 均等 / +1.0: まとまりやすい）
    /// </summary>
    public double AlbumAffinity
    {
        get => _albumAffinity;
        init => _albumAffinity = NormalizeParameter(value);
    }

    /// <summary>
    /// 年代の連続性・分散パラメータ（-1.0: 年代を分散 / 0.0: 均等 / +1.0: 近い年代が繋がりやすい）
    /// </summary>
    public double YearAffinity
    {
        get => _yearAffinity;
        init => _yearAffinity = NormalizeParameter(value);
    }

    /// <summary>
    /// 再生回数バランスパラメータ（-1.0: 未再生・低再生回数優先 / 0.0: 均等 / +1.0: よく聴く曲優先）
    /// </summary>
    public double PlayCountBalance
    {
        get => _playCountBalance;
        init => _playCountBalance = NormalizeParameter(value);
    }

    /// <summary>
    /// すべての設定値が既定値（一巡保証モードかつ全パラメータ 0.0）であるかどうかを取得します
    /// </summary>
    public bool IsDefault =>
        Mode == ShuffleMode.FullCycle &&
        ArtistAffinity == 0.0 &&
        AlbumAffinity == 0.0 &&
        YearAffinity == 0.0 &&
        PlayCountBalance == 0.0;

    /// <summary>
    /// 既定値で <see cref="ShuffleSettings"/> を初期化します
    /// </summary>
    public ShuffleSettings()
    {
    }

    /// <summary>
    /// 各パラメータを指定して <see cref="ShuffleSettings"/> を初期化します
    /// </summary>
    /// <param name="mode">選曲モード</param>
    /// <param name="artistAffinity">アーティスト連続性・分散パラメータ</param>
    /// <param name="albumAffinity">アルバム連続性・分散パラメータ</param>
    /// <param name="yearAffinity">年代連続性・分散パラメータ</param>
    /// <param name="playCountBalance">再生回数バランスパラメータ</param>
    public ShuffleSettings(
        ShuffleMode mode,
        double artistAffinity = 0.0,
        double albumAffinity = 0.0,
        double yearAffinity = 0.0,
        double playCountBalance = 0.0)
    {
        Mode = mode;
        ArtistAffinity = artistAffinity;
        AlbumAffinity = albumAffinity;
        YearAffinity = yearAffinity;
        PlayCountBalance = playCountBalance;
    }

    /// <summary>
    /// 選曲モードを更新した新しい <see cref="ShuffleSettings"/> インスタンスを返します
    /// </summary>
    /// <param name="mode">更新後の選曲モード</param>
    /// <returns>更新された <see cref="ShuffleSettings"/></returns>
    public ShuffleSettings WithMode(ShuffleMode mode) => this with { Mode = mode };

    /// <summary>
    /// アーティスト連続性・分散パラメータを更新した新しい <see cref="ShuffleSettings"/> インスタンスを返します
    /// </summary>
    /// <param name="artistAffinity">更新後のパラメータ値</param>
    /// <returns>更新された <see cref="ShuffleSettings"/></returns>
    public ShuffleSettings WithArtistAffinity(double artistAffinity) => this with { ArtistAffinity = artistAffinity };

    /// <summary>
    /// アルバム連続性・分散パラメータを更新した新しい <see cref="ShuffleSettings"/> インスタンスを返します
    /// </summary>
    /// <param name="albumAffinity">更新後のパラメータ値</param>
    /// <returns>更新された <see cref="ShuffleSettings"/></returns>
    public ShuffleSettings WithAlbumAffinity(double albumAffinity) => this with { AlbumAffinity = albumAffinity };

    /// <summary>
    /// 年代連続性・分散パラメータを更新した新しい <see cref="ShuffleSettings"/> インスタンスを返します
    /// </summary>
    /// <param name="yearAffinity">更新後のパラメータ値</param>
    /// <returns>更新された <see cref="ShuffleSettings"/></returns>
    public ShuffleSettings WithYearAffinity(double yearAffinity) => this with { YearAffinity = yearAffinity };

    /// <summary>
    /// 再生回数バランスパラメータを更新した新しい <see cref="ShuffleSettings"/> インスタンスを返します
    /// </summary>
    /// <param name="playCountBalance">更新後のパラメータ値</param>
    /// <returns>更新された <see cref="ShuffleSettings"/></returns>
    public ShuffleSettings WithPlayCountBalance(double playCountBalance) => this with { PlayCountBalance = playCountBalance };

    /// <summary>
    /// パラメータ値を有効範囲（-1.0〜+1.0）へ安全に正規化します（NaN / Infinity は 0.0、-0.0 は +0.0 へ正規化）
    /// </summary>
    /// <param name="value">正規化対象のパラメータ値</param>
    /// <returns>正規化済みのパラメータ値</returns>
    public static double NormalizeParameter(double value)
    {
        if (!double.IsFinite(value))
        {
            return 0.0;
        }

        double clamped = Math.Clamp(value, MinParameterValue, MaxParameterValue);
        return clamped == 0.0 ? 0.0 : clamped;
    }
}
