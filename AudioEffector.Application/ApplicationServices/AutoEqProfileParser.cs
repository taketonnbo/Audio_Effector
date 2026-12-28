using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// AutoEQ（Equalizer APO の ParametricEQ / GraphicEQ 形式）プロファイルテキストを解析し、
/// 標準 10 バンドの <see cref="EqualizerPreset"/> およびプリアンプ値へ変換するパーサー
/// </summary>
public static class AutoEqProfileParser
{
    private const float MIN_BAND_GAIN_DB = -10.0f;
    private const float MAX_BAND_GAIN_DB = 10.0f;
    private const double DEFAULT_Q = 1.41;

    private static readonly Regex PreampRegex = new(
        @"^\s*Preamp\s*:\s*([+-]?\d+(?:\.\d+)?)\s*dB\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ParametricFilterRegex = new(
        @"^\s*Filter\s+\d+\s*:\s*(ON|OFF)\s+(PK|LSC|HSC|LS|HS)\s+Fc\s+(\d+(?:\.\d+)?)\s*Hz\s+Gain\s+([+-]?\d+(?:\.\d+)?)\s*dB(?:\s+Q\s+(\d+(?:\.\d+)?))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex GraphicEqRegex = new(
        @"^\s*GraphicEQ\s*:\s*(.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// AutoEQ（Equalizer APO 形式）テキストを解析して 10 バンドプリセットへ変換します
    /// </summary>
    /// <param name="text">入力プロファイルテキスト</param>
    /// <param name="presetName">生成するプリセット名</param>
    /// <returns>解析結果または日本語エラーメッセージを含む <see cref="Result{T}"/></returns>
    public static Result<AutoEqParseResult> Parse(string? text, string? presetName)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Result.Failure<AutoEqParseResult>("AutoEQ プロファイルのテキストが空です。ファイルを選択するかテキストを貼り付けてください。");
        }

        string safeName = string.IsNullOrWhiteSpace(presetName) ? "AutoEQ Preset" : presetName.Trim();

        float? preampDb = null;
        var parametricFilters = new List<(string FilterType, double FrequencyHz, double GainDb, double Q)>();
        var graphicPoints = new List<(double FrequencyHz, double GainDb)>();

        string[] lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            Match preampMatch = PreampRegex.Match(line);
            if (preampMatch.Success &&
                float.TryParse(preampMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedPreamp))
            {
                preampDb = EqualizerSettings.NormalizePreampDb(parsedPreamp);
                continue;
            }

            Match pkMatch = ParametricFilterRegex.Match(line);
            if (pkMatch.Success)
            {
                if (!string.Equals(pkMatch.Groups[1].Value, "ON", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (double.TryParse(pkMatch.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double fc) &&
                    double.TryParse(pkMatch.Groups[4].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double gain) &&
                    fc > 0.0 && double.IsFinite(gain))
                {
                    double q = DEFAULT_Q;
                    if (pkMatch.Groups[5].Success &&
                        double.TryParse(pkMatch.Groups[5].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedQ) &&
                        parsedQ > 0.0 && double.IsFinite(parsedQ))
                    {
                        q = parsedQ;
                    }

                    string filterType = pkMatch.Groups[2].Value.ToUpperInvariant();
                    parametricFilters.Add((filterType, fc, gain, q));
                }

                continue;
            }

            Match graphicMatch = GraphicEqRegex.Match(line);
            if (graphicMatch.Success)
            {
                ParseGraphicEqPairs(graphicMatch.Groups[1].Value, graphicPoints);
            }
        }

        if (parametricFilters.Count == 0 && graphicPoints.Count == 0)
        {
            return Result.Failure<AutoEqParseResult>(
                "AutoEQ（Equalizer APO）形式の有効なフィルター定義が見つかりませんでした。ParametricEQ（Filter N: ON PK ...）または GraphicEQ: 形式のテキストを指定してください。");
        }

        float[] mappedGains;
        string sourceFormat;
        int filterCount;

        if (parametricFilters.Count > 0)
        {
            mappedGains = MapParametricFiltersTo10Bands(parametricFilters);
            sourceFormat = "ParametricEQ";
            filterCount = parametricFilters.Count;
        }
        else
        {
            mappedGains = MapGraphicPointsTo10Bands(graphicPoints);
            sourceFormat = "GraphicEQ";
            filterCount = graphicPoints.Count;
        }

        var bands = new FrequencyBand[EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Length];
        for (int i = 0; i < bands.Length; i++)
        {
            bands[i] = new FrequencyBand(EqualizerPreset.STANDARD_10_BAND_FREQUENCIES[i], Gain.FromDecibels(mappedGains[i]));
        }

        var preset = new EqualizerPreset(safeName, bands, isCustom: true, preampDb: preampDb);
        return Result.Success(new AutoEqParseResult(preset, preampDb, sourceFormat, filterCount));
    }

    private static void ParseGraphicEqPairs(string payload, List<(double FrequencyHz, double GainDb)> points)
    {
        string[] entries = payload.Split(';', StringSplitOptions.RemoveEmptyEntries);
        foreach (string entry in entries)
        {
            string[] tokens = entry.Trim().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length >= 2 &&
                double.TryParse(tokens[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double freq) &&
                double.TryParse(tokens[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double gain) &&
                freq > 0.0 && double.IsFinite(gain))
            {
                points.Add((freq, gain));
            }
        }
    }

    private static float[] MapParametricFiltersTo10Bands(List<(string FilterType, double FrequencyHz, double GainDb, double Q)> filters)
    {
        float[] standardFreqs = EqualizerPreset.STANDARD_10_BAND_FREQUENCIES;
        var result = new float[standardFreqs.Length];

        for (int i = 0; i < standardFreqs.Length; i++)
        {
            double targetFreq = standardFreqs[i];
            double totalDb = 0.0;
            foreach (var (filterType, fc, gainDb, q) in filters)
            {
                if (filterType is "LSC" or "LS")
                {
                    totalDb += EvaluateShelfResponseDb(targetFreq, fc, gainDb, q, isHighShelf: false);
                }
                else if (filterType is "HSC" or "HS")
                {
                    totalDb += EvaluateShelfResponseDb(targetFreq, fc, gainDb, q, isHighShelf: true);
                }
                else
                {
                    Span<float> fSpan = [(float)fc];
                    Span<float> gSpan = [(float)gainDb];
                    totalDb += EqualizerCurveCalculator.EvaluateCompositeResponseDb(targetFreq, fSpan, gSpan, q);
                }
            }

            result[i] = ClampAndRoundGain(totalDb);
        }

        return result;
    }

    private static double EvaluateShelfResponseDb(
        double frequencyHz,
        double centerFreqHz,
        double gainDb,
        double q,
        bool isHighShelf,
        double sampleRate = EqualizerCurveCalculator.DEFAULT_SAMPLE_RATE)
    {
        if (!double.IsFinite(gainDb) || Math.Abs(gainDb) < 1e-4)
        {
            return 0.0;
        }

        double nyquist = sampleRate * 0.5;
        if (centerFreqHz <= 0.0 || centerFreqHz >= nyquist || q <= 0.0)
        {
            return 0.0;
        }

        double clampedFreq = Math.Clamp(frequencyHz, 1.0, nyquist * 0.999);
        double omega = 2.0 * Math.PI * clampedFreq / sampleRate;
        double sinHalf = Math.Sin(omega * 0.5);
        double phi = sinHalf * sinHalf;

        double w0 = 2.0 * Math.PI * centerFreqHz / sampleRate;
        double cosW0 = Math.Cos(w0);
        double alpha = Math.Sin(w0) / (2.0 * q);
        double aAmp = Math.Pow(10.0, gainDb / 40.0);
        double twoSqrtAAlpha = 2.0 * Math.Sqrt(aAmp) * alpha;

        double b0, b1, b2, a0, a1, a2;
        if (isHighShelf)
        {
            b0 = aAmp * ((aAmp + 1.0) + ((aAmp - 1.0) * cosW0) + twoSqrtAAlpha);
            b1 = -2.0 * aAmp * ((aAmp - 1.0) + ((aAmp + 1.0) * cosW0));
            b2 = aAmp * ((aAmp + 1.0) + ((aAmp - 1.0) * cosW0) - twoSqrtAAlpha);
            a0 = (aAmp + 1.0) - ((aAmp - 1.0) * cosW0) + twoSqrtAAlpha;
            a1 = 2.0 * ((aAmp - 1.0) - ((aAmp + 1.0) * cosW0));
            a2 = (aAmp + 1.0) - ((aAmp - 1.0) * cosW0) - twoSqrtAAlpha;
        }
        else
        {
            b0 = aAmp * ((aAmp + 1.0) - ((aAmp - 1.0) * cosW0) + twoSqrtAAlpha);
            b1 = 2.0 * aAmp * ((aAmp - 1.0) - ((aAmp + 1.0) * cosW0));
            b2 = aAmp * ((aAmp + 1.0) - ((aAmp - 1.0) * cosW0) - twoSqrtAAlpha);
            a0 = (aAmp + 1.0) + ((aAmp - 1.0) * cosW0) + twoSqrtAAlpha;
            a1 = -2.0 * ((aAmp - 1.0) + ((aAmp + 1.0) * cosW0));
            a2 = (aAmp + 1.0) + ((aAmp - 1.0) * cosW0) - twoSqrtAAlpha;
        }

        double numSum = b0 + b1 + b2;
        double denSum = a0 + a1 + a2;
        double numerator = (numSum * numSum)
            - (4.0 * ((b0 * b1) + (4.0 * b0 * b2) + (b1 * b2)) * phi)
            + (16.0 * b0 * b2 * phi * phi);
        double denominator = (denSum * denSum)
            - (4.0 * ((a0 * a1) + (4.0 * a0 * a2) + (a1 * a2)) * phi)
            + (16.0 * a0 * a2 * phi * phi);

        return (numerator > 1e-12 && denominator > 1e-12)
            ? 10.0 * Math.Log10(numerator / denominator)
            : 0.0;
    }

    private static float[] MapGraphicPointsTo10Bands(List<(double FrequencyHz, double GainDb)> rawPoints)
    {
        var sorted = rawPoints
            .GroupBy(p => p.FrequencyHz)
            .Select(g => (FrequencyHz: g.Key, GainDb: g.Last().GainDb))
            .OrderBy(p => p.FrequencyHz)
            .ToList();

        float[] standardFreqs = EqualizerPreset.STANDARD_10_BAND_FREQUENCIES;
        var result = new float[standardFreqs.Length];

        for (int i = 0; i < standardFreqs.Length; i++)
        {
            double targetFreq = standardFreqs[i];
            double interpolated = InterpolateLogFrequency(targetFreq, sorted);
            result[i] = ClampAndRoundGain(interpolated);
        }

        return result;
    }

    private static double InterpolateLogFrequency(double targetFreq, List<(double FrequencyHz, double GainDb)> sorted)
    {
        if (sorted.Count == 1 || targetFreq <= sorted[0].FrequencyHz)
        {
            return sorted[0].GainDb;
        }

        if (targetFreq >= sorted[^1].FrequencyHz)
        {
            return sorted[^1].GainDb;
        }

        double logTarget = Math.Log10(targetFreq);
        for (int i = 0; i < sorted.Count - 1; i++)
        {
            var left = sorted[i];
            var right = sorted[i + 1];
            if (targetFreq >= left.FrequencyHz && targetFreq <= right.FrequencyHz)
            {
                double logLeft = Math.Log10(left.FrequencyHz);
                double logRight = Math.Log10(right.FrequencyHz);
                double span = logRight - logLeft;
                if (span <= 1e-9)
                {
                    return left.GainDb;
                }

                double t = (logTarget - logLeft) / span;
                return left.GainDb + ((right.GainDb - left.GainDb) * t);
            }
        }

        return sorted[^1].GainDb;
    }

    private static float ClampAndRoundGain(double gainDb)
    {
        if (!double.IsFinite(gainDb))
        {
            return 0.0f;
        }

        double clamped = Math.Clamp(gainDb, MIN_BAND_GAIN_DB, MAX_BAND_GAIN_DB);
        double rounded = Math.Round(clamped, 1, MidpointRounding.AwayFromZero);
        return rounded == 0.0 ? 0.0f : (float)rounded;
    }
}

/// <summary>
/// AutoEQ（Equalizer APO 形式）テキストの解析結果を表します
/// </summary>
/// <param name="Preset">標準 10 バンドへ変換されたイコライザープリセット</param>
/// <param name="PreampDb">抽出されたプリアンプゲイン（dB、未記載の場合は null）</param>
/// <param name="SourceFormat">検出された入力形式（"ParametricEQ" または "GraphicEQ"）</param>
/// <param name="ParsedFilterCount">解析に採用されたフィルターまたは周波数ポイント数</param>
public sealed record AutoEqParseResult(
    EqualizerPreset Preset,
    float? PreampDb,
    string SourceFormat,
    int ParsedFilterCount);
