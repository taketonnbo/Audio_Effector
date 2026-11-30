using System;

namespace AudioEffector.Domain.Services;

/// <summary>
/// イコライザーの周波数特性カーブ（10バンドPeaking EQ合成応答）および対数周波数・dB座標変換を計算するドメインサービス
/// </summary>
public static class EqualizerCurveCalculator
{
    /// <summary>
    /// 描画対象の最低周波数（Hz）
    /// </summary>
    public const double MIN_FREQUENCY_HZ = 20.0;

    /// <summary>
    /// 描画対象の最高周波数（Hz）
    /// </summary>
    public const double MAX_FREQUENCY_HZ = 20000.0;

    /// <summary>
    /// グラフ縦軸の最小ゲイン（dB）
    /// </summary>
    public const double GRAPH_MIN_GAIN_DB = -12.0;

    /// <summary>
    /// グラフ縦軸の最大ゲイン（dB）
    /// </summary>
    public const double GRAPH_MAX_GAIN_DB = 12.0;

    /// <summary>
    /// バンド操作の最小ゲイン（dB）
    /// </summary>
    public const float BAND_MIN_GAIN_DB = -10.0f;

    /// <summary>
    /// バンド操作の最大ゲイン（dB）
    /// </summary>
    public const float BAND_MAX_GAIN_DB = 10.0f;

    /// <summary>
    /// EqualizerDsp と同一の既定 Q 値
    /// </summary>
    public const double DEFAULT_BIQUAD_Q = 0.8;

    /// <summary>
    /// 周波数応答計算の既定サンプリングレート（Hz）
    /// </summary>
    public const double DEFAULT_SAMPLE_RATE = 44100.0;

    private static readonly double LogMinFreq = Math.Log10(MIN_FREQUENCY_HZ);
    private static readonly double LogFreqSpan = Math.Log10(MAX_FREQUENCY_HZ) - LogMinFreq;

    /// <summary>
    /// 周波数（Hz）を対数横軸の正規化 X 座標（0.0〜1.0）へ変換します
    /// </summary>
    /// <param name="frequencyHz">周波数（Hz）</param>
    /// <returns>正規化 X 座標（0.0〜1.0）</returns>
    public static double FrequencyToNormalizedX(double frequencyHz)
    {
        if (!double.IsFinite(frequencyHz) || frequencyHz <= MIN_FREQUENCY_HZ)
        {
            return 0.0;
        }

        if (frequencyHz >= MAX_FREQUENCY_HZ)
        {
            return 1.0;
        }

        return Math.Clamp((Math.Log10(frequencyHz) - LogMinFreq) / LogFreqSpan, 0.0, 1.0);
    }

    /// <summary>
    /// 正規化 X 座標（0.0〜1.0）を対数周波数（Hz）へ変換します
    /// </summary>
    /// <param name="normalizedX">正規化 X 座標（0.0〜1.0）</param>
    /// <returns>周波数（Hz）</returns>
    public static double NormalizedXToFrequency(double normalizedX)
    {
        if (!double.IsFinite(normalizedX))
        {
            return MIN_FREQUENCY_HZ;
        }

        double clamped = Math.Clamp(normalizedX, 0.0, 1.0);
        return Math.Pow(10.0, LogMinFreq + (clamped * LogFreqSpan));
    }

    /// <summary>
    /// ゲイン（dB）をグラフ縦軸の正規化 Y 座標（0.0=上端+12dB、1.0=下端-12dB）へ変換します
    /// </summary>
    /// <param name="gainDb">ゲイン（dB）</param>
    /// <returns>正規化 Y 座標（0.0〜1.0）</returns>
    public static double GainDbToNormalizedY(double gainDb)
    {
        if (!double.IsFinite(gainDb))
        {
            return 0.5;
        }

        double clamped = Math.Clamp(gainDb, GRAPH_MIN_GAIN_DB, GRAPH_MAX_GAIN_DB);
        return (GRAPH_MAX_GAIN_DB - clamped) / (GRAPH_MAX_GAIN_DB - GRAPH_MIN_GAIN_DB);
    }

    /// <summary>
    /// グラフ縦軸の正規化 Y 座標（0.0=上端+12dB、1.0=下端-12dB）をバンド操作用ゲイン（-10.0〜+10.0 dB）へ変換します
    /// </summary>
    /// <param name="normalizedY">正規化 Y 座標（0.0〜1.0）</param>
    /// <returns>バンドゲイン（-10.0f〜+10.0f dB、0.1dB 丸め）</returns>
    public static float NormalizedYToBandGainDb(double normalizedY)
    {
        if (!double.IsFinite(normalizedY))
        {
            return 0.0f;
        }

        double clampedY = Math.Clamp(normalizedY, 0.0, 1.0);
        double gain = GRAPH_MAX_GAIN_DB - (clampedY * (GRAPH_MAX_GAIN_DB - GRAPH_MIN_GAIN_DB));
        double clampedGain = Math.Clamp(gain, BAND_MIN_GAIN_DB, BAND_MAX_GAIN_DB);
        double rounded = Math.Round(clampedGain, 1, MidpointRounding.AwayFromZero);
        return rounded == 0.0 ? 0.0f : (float)rounded;
    }

    /// <summary>
    /// 指定周波数における全バンド Peaking EQ フィルターの合成振幅応答（dB）を算出します
    /// </summary>
    /// <param name="frequencyHz">評価対象の周波数（Hz）</param>
    /// <param name="bandFrequencies">各バンドの中心周波数配列（Hz）</param>
    /// <param name="bandGainsDb">各バンドのゲイン配列（dB）</param>
    /// <param name="q">Peaking EQ の Q 値</param>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <returns>合成ゲイン応答（dB）</returns>
    public static double EvaluateCompositeResponseDb(
        double frequencyHz,
        ReadOnlySpan<float> bandFrequencies,
        ReadOnlySpan<float> bandGainsDb,
        double q = DEFAULT_BIQUAD_Q,
        double sampleRate = DEFAULT_SAMPLE_RATE)
    {
        int count = Math.Min(bandFrequencies.Length, bandGainsDb.Length);
        if (count == 0 || !double.IsFinite(frequencyHz) || frequencyHz <= 0.0 || sampleRate <= 0.0 || q <= 0.0)
        {
            return 0.0;
        }

        double nyquist = sampleRate * 0.5;
        double clampedFreq = Math.Clamp(frequencyHz, 1.0, nyquist * 0.999);
        double omega = 2.0 * Math.PI * clampedFreq / sampleRate;
        double sinHalf = Math.Sin(omega * 0.5);
        double phi = sinHalf * sinHalf;

        double totalDb = 0.0;
        for (int i = 0; i < count; i++)
        {
            double gainDb = bandGainsDb[i];
            if (!double.IsFinite(gainDb) || Math.Abs(gainDb) < 1e-4)
            {
                continue;
            }

            double centerFreq = bandFrequencies[i];
            if (!double.IsFinite(centerFreq) || centerFreq <= 0.0 || centerFreq >= nyquist)
            {
                continue;
            }

            double w0 = 2.0 * Math.PI * centerFreq / sampleRate;
            double cosW0 = Math.Cos(w0);
            double alpha = Math.Sin(w0) / (2.0 * q);
            double aAmp = Math.Pow(10.0, gainDb / 40.0);

            double b0 = 1.0 + (alpha * aAmp);
            double b1 = -2.0 * cosW0;
            double b2 = 1.0 - (alpha * aAmp);
            double a0 = 1.0 + (alpha / aAmp);
            double a1 = -2.0 * cosW0;
            double a2 = 1.0 - (alpha / aAmp);

            double numSum = b0 + b1 + b2;
            double denSum = a0 + a1 + a2;
            double numerator = (numSum * numSum)
                - (4.0 * ((b0 * b1) + (4.0 * b0 * b2) + (b1 * b2)) * phi)
                + (16.0 * b0 * b2 * phi * phi);
            double denominator = (denSum * denSum)
                - (4.0 * ((a0 * a1) + (4.0 * a0 * a2) + (a1 * a2)) * phi)
                + (16.0 * a0 * a2 * phi * phi);

            if (numerator > 1e-12 && denominator > 1e-12)
            {
                totalDb += 10.0 * Math.Log10(numerator / denominator);
            }
        }

        return totalDb;
    }
}
