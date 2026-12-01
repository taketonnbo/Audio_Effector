using System;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// シャッフル再生の選曲モードを表す列挙体
/// </summary>
public enum ShuffleMode
{
    /// <summary>全曲を一巡してから再シャッフルするモード（既定値）</summary>
    FullCycle = 0,

    /// <summary>重み・連続性スコアに応じて毎曲確率抽選するモード（ラジオ風）</summary>
    Probabilistic = 1
}

/// <summary>
/// シャッフル再生のカスタマイズ設定を保持するモデルクラス
/// </summary>
public sealed class ShuffleSettings : IEquatable<ShuffleSettings>
{
    /// <summary>各カスタマイズパラメータの下限値</summary>
    public const double MinParameterValue = -1.0;

    /// <summary>各カスタマイズパラメータの上限値</summary>
    public const double MaxParameterValue = 1.0;

    private ShuffleMode _mode = ShuffleMode.FullCycle;
    private double _artistAffinity;
    private double _albumAffinity;
    private double _yearAffinity;
    private double _playCountBalance;

    /// <summary>
    /// シャッフル再生の選曲モード（既定: <see cref="ShuffleMode.FullCycle"/>、未定義値は既定値へフォールバック）
    /// </summary>
    public ShuffleMode Mode
    {
        get => Enum.IsDefined(_mode) ? _mode : ShuffleMode.FullCycle;
        set => _mode = Enum.IsDefined(value) ? value : ShuffleMode.FullCycle;
    }

    /// <summary>
    /// アーティストの連続性・分散パラメータ（-1.0: 強く分散 / 0.0: 均等 / +1.0: まとまりやすい）
    /// </summary>
    public double ArtistAffinity
    {
        get => NormalizeParameter(_artistAffinity);
        set => _artistAffinity = NormalizeParameter(value);
    }

    /// <summary>
    /// アルバムの連続性・分散パラメータ（-1.0: 強く分散 / 0.0: 均等 / +1.0: まとまりやすい）
    /// </summary>
    public double AlbumAffinity
    {
        get => NormalizeParameter(_albumAffinity);
        set => _albumAffinity = NormalizeParameter(value);
    }

    /// <summary>
    /// 年代の連続性・分散パラメータ（-1.0: 年代を分散 / 0.0: 均等 / +1.0: 近い年代が繋がりやすい）
    /// </summary>
    public double YearAffinity
    {
        get => NormalizeParameter(_yearAffinity);
        set => _yearAffinity = NormalizeParameter(value);
    }

    /// <summary>
    /// 再生回数バランスパラメータ（-1.0: 未再生・低再生回数優先 / 0.0: 均等 / +1.0: よく聴く曲優先）
    /// </summary>
    public double PlayCountBalance
    {
        get => NormalizeParameter(_playCountBalance);
        set => _playCountBalance = NormalizeParameter(value);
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

    /// <summary>
    /// 現在の設定値のディープコピーを生成します
    /// </summary>
    /// <returns>複製された <see cref="ShuffleSettings"/> インスタンス</returns>
    public ShuffleSettings Clone() => new()
    {
        Mode = Mode,
        ArtistAffinity = ArtistAffinity,
        AlbumAffinity = AlbumAffinity,
        YearAffinity = YearAffinity,
        PlayCountBalance = PlayCountBalance,
    };

    /// <summary>
    /// すべてのシャッフル設定を既定値へリセットします
    /// </summary>
    public void ResetToDefaults()
    {
        _mode = ShuffleMode.FullCycle;
        _artistAffinity = 0.0;
        _albumAffinity = 0.0;
        _yearAffinity = 0.0;
        _playCountBalance = 0.0;
    }

    /// <inheritdoc />
    public bool Equals(ShuffleSettings? other)
    {
        if (ReferenceEquals(null, other))
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return Mode == other.Mode
            && ArtistAffinity.Equals(other.ArtistAffinity)
            && AlbumAffinity.Equals(other.AlbumAffinity)
            && YearAffinity.Equals(other.YearAffinity)
            && PlayCountBalance.Equals(other.PlayCountBalance);
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as ShuffleSettings);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        Mode,
        ArtistAffinity,
        AlbumAffinity,
        YearAffinity,
        PlayCountBalance);
}
