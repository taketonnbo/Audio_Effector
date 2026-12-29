using System;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// UI 上の音量値（0.0〜1.0）を聴感上自然な対数（dB）カーブに基づくリニア振幅ゲインへ変換するユーティリティ
/// </summary>
public static class VolumeCurve
{
    /// <summary>
    /// 対数音量カーブのダイナミックレンジ（dB）
    /// </summary>
    /// <remarks>
    /// UI 音量 1%〜100% の範囲を 0.6 dB/1%（5% ショートカット 1 回あたり 3.0 dB）の等間隔 dB スケールへ割り当て、
    /// 1% 時点で約 -59.4 dB・10% 時点で -54.0 dB・50% 時点で -30.0 dB・100% 時点で厳密に 0.0 dB（ゲイン 1.0f）とする。
    /// </remarks>
    public const double DynamicRangeDb = 60.0;

    /// <summary>
    /// UI 音量値（0.0〜1.0）を音声出力段へ適用するリニア振幅ゲイン（0.0〜1.0）へ変換します
    /// </summary>
    /// <param name="uiVolume">UI 上の音量値（0.0〜1.0。範囲外および非有限値も安全にクランプ）</param>
    /// <returns>
    /// リニア振幅ゲイン（0.0〜1.0）。
    /// <paramref name="uiVolume"/> が <c>0.0f</c> 以下・<see cref="float.NaN"/>・<see cref="float.NegativeInfinity"/> の場合は厳密に <c>0.0f</c>、
    /// <c>1.0f</c> 以上（<see cref="float.PositiveInfinity"/> を含む）の場合は厳密に <c>1.0f</c> を返す
    /// </returns>
    public static float ToLinearGain(float uiVolume)
    {
        if (float.IsNaN(uiVolume) || uiVolume <= 0.0f)
        {
            return 0.0f;
        }

        if (uiVolume >= 1.0f)
        {
            return 1.0f;
        }

        double attenuationDb = (uiVolume - 1.0) * DynamicRangeDb;
        float linearGain = (float)Math.Pow(10.0, attenuationDb / 20.0);
        return Math.Clamp(linearGain, 0.0f, 1.0f);
    }
}
