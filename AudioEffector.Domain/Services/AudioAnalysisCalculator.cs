using System;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Services;

/// <summary>
/// ステレオ時間領域波形およびFFT振幅配列から位相相関・Peak/RMS・クレストファクター・LUFS・支配周波数・スペクトル特徴量をゼロアロケーションで算出するドメインサービス
/// </summary>
public class AudioAnalysisCalculator : IAudioAnalysisCalculator
{
    private const double LinearSilenceThreshold = 1e-5; // -100 dBFS 相当
    private const double CorrelationSilenceThreshold = 1e-12;
    private const double FftSilenceThreshold = 1e-7;
    private const double LowMidBoundaryHz = 250.0;
    private const double MidHighBoundaryHz = 2500.0;
    private const double MinNoteFrequencyHz = 16.0;
    private const double MaxNoteFrequencyHz = 13289.75; // G#9 相当

    private static readonly string[] NoteNames =
    [
        "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"
    ];

    // MIDI ノート 0 (C-1) 〜 127 (G9) の事前生成テーブル（フレーム毎の文字列アロケーションを回避）
    private static readonly string[] MidiNoteTable = CreateMidiNoteTable();

    private readonly record struct BiquadCoefficients(
        double B0,
        double B1,
        double B2,
        double A1,
        double A2);

    /// <inheritdoc />
    public AudioAnalysisSnapshot Analyze(
        ReadOnlySpan<float> leftSamples,
        ReadOnlySpan<float> rightSamples,
        ReadOnlySpan<double> fftMagnitudes,
        int sampleRate)
    {
        int sampleCount = Math.Min(leftSamples.Length, rightSamples.Length);

        double peakLeftDb = AudioAnalysisSnapshot.MinLevelDb;
        double peakRightDb = AudioAnalysisSnapshot.MinLevelDb;
        double rmsLeftDb = AudioAnalysisSnapshot.MinLevelDb;
        double rmsRightDb = AudioAnalysisSnapshot.MinLevelDb;
        double crestFactorDb = 0.0;
        double phaseCorrelation = 0.0;
        double momentaryLufs = AudioAnalysisSnapshot.MinLufs;

        if (sampleCount > 0)
        {
            double peakL = 0.0;
            double peakR = 0.0;
            double sumSqL = 0.0;
            double sumSqR = 0.0;
            double sumLR = 0.0;

            for (int i = 0; i < sampleCount; i++)
            {
                double l = leftSamples[i];
                double r = rightSamples[i];

                if (!double.IsFinite(l))
                {
                    l = 0.0;
                }

                if (!double.IsFinite(r))
                {
                    r = 0.0;
                }

                double absL = Math.Abs(l);
                double absR = Math.Abs(r);

                if (absL > peakL)
                {
                    peakL = absL;
                }

                if (absR > peakR)
                {
                    peakR = absR;
                }

                sumSqL += l * l;
                sumSqR += r * r;
                sumLR += l * r;
            }

            double rmsL = Math.Sqrt(sumSqL / sampleCount);
            double rmsR = Math.Sqrt(sumSqR / sampleCount);

            peakLeftDb = LinearToDb(peakL);
            peakRightDb = LinearToDb(peakR);
            rmsLeftDb = LinearToDb(rmsL);
            rmsRightDb = LinearToDb(rmsR);

            double overallPeak = Math.Max(peakL, peakR);
            double overallRms = Math.Sqrt((sumSqL + sumSqR) / (2.0 * sampleCount));
            if (overallPeak > LinearSilenceThreshold && overallRms > LinearSilenceThreshold)
            {
                crestFactorDb = Math.Max(0.0, LinearToDb(overallPeak) - LinearToDb(overallRms));
            }

            double corrDenom = Math.Sqrt(sumSqL * sumSqR);
            if (corrDenom > CorrelationSilenceThreshold)
            {
                phaseCorrelation = Math.Clamp(sumLR / corrDenom, -1.0, 1.0);
            }

            momentaryLufs = CalculateMomentaryLufs(
                leftSamples.Slice(0, sampleCount),
                rightSamples.Slice(0, sampleCount),
                sampleRate);
        }

        (double dominantFreqHz, string dominantNoteName) = CalculateDominantFrequency(fftMagnitudes, sampleRate);
        (double centroidHz, double lowRatio, double midRatio, double highRatio) = CalculateSpectralFeatures(fftMagnitudes, sampleRate);

        return new AudioAnalysisSnapshot(
            peakLeftDb: Sanitize(peakLeftDb, AudioAnalysisSnapshot.MinLevelDb),
            peakRightDb: Sanitize(peakRightDb, AudioAnalysisSnapshot.MinLevelDb),
            rmsLeftDb: Sanitize(rmsLeftDb, AudioAnalysisSnapshot.MinLevelDb),
            rmsRightDb: Sanitize(rmsRightDb, AudioAnalysisSnapshot.MinLevelDb),
            crestFactorDb: Sanitize(crestFactorDb, 0.0),
            phaseCorrelation: Math.Clamp(Sanitize(phaseCorrelation, 0.0), -1.0, 1.0),
            momentaryLufs: Math.Max(AudioAnalysisSnapshot.MinLufs, Sanitize(momentaryLufs, AudioAnalysisSnapshot.MinLufs)),
            dominantFrequencyHz: Math.Max(0.0, Sanitize(dominantFreqHz, 0.0)),
            dominantNoteName: dominantNoteName,
            spectralCentroidHz: Math.Max(0.0, Sanitize(centroidHz, 0.0)),
            lowBandRatio: Math.Clamp(Sanitize(lowRatio, 0.0), 0.0, 1.0),
            midBandRatio: Math.Clamp(Sanitize(midRatio, 0.0), 0.0, 1.0),
            highBandRatio: Math.Clamp(Sanitize(highRatio, 0.0), 0.0, 1.0));
    }

    /// <inheritdoc />
    public double CalculatePhaseCorrelation(
        ReadOnlySpan<float> leftSamples,
        ReadOnlySpan<float> rightSamples)
    {
        int sampleCount = Math.Min(leftSamples.Length, rightSamples.Length);
        if (sampleCount == 0)
        {
            return 0.0;
        }

        double sumSqL = 0.0;
        double sumSqR = 0.0;
        double sumLR = 0.0;

        for (int i = 0; i < sampleCount; i++)
        {
            double l = leftSamples[i];
            double r = rightSamples[i];

            if (!double.IsFinite(l))
            {
                l = 0.0;
            }

            if (!double.IsFinite(r))
            {
                r = 0.0;
            }

            sumSqL += l * l;
            sumSqR += r * r;
            sumLR += l * r;
        }

        double denom = Math.Sqrt(sumSqL * sumSqR);
        if (denom <= CorrelationSilenceThreshold || !double.IsFinite(denom))
        {
            return 0.0;
        }

        double correlation = sumLR / denom;
        return double.IsFinite(correlation) ? Math.Clamp(correlation, -1.0, 1.0) : 0.0;
    }

    /// <inheritdoc />
    public double CalculateMomentaryLufs(
        ReadOnlySpan<float> leftSamples,
        ReadOnlySpan<float> rightSamples,
        int sampleRate)
    {
        int sampleCount = Math.Min(leftSamples.Length, rightSamples.Length);
        if (sampleCount == 0 || sampleRate <= 0)
        {
            return AudioAnalysisSnapshot.MinLufs;
        }

        // ITU-R BS.1770 準拠の簡易 K-weighting（Stage 1: High-shelf +4dB, Stage 2: High-pass 38Hz）
        BiquadCoefficients stage1 = CreateKWeightingShelf(sampleRate);
        BiquadCoefficients stage2 = CreateKWeightingHighPass(sampleRate);

        double meanSqL = ComputeFilteredMeanSquare(leftSamples.Slice(0, sampleCount), stage1, stage2);
        double meanSqR = ComputeFilteredMeanSquare(rightSamples.Slice(0, sampleCount), stage1, stage2);

        double weightedEnergy = meanSqL + meanSqR;
        if (weightedEnergy <= 1e-12 || !double.IsFinite(weightedEnergy))
        {
            return AudioAnalysisSnapshot.MinLufs;
        }

        double lufs = -0.691 + (10.0 * Math.Log10(weightedEnergy));
        if (!double.IsFinite(lufs) || lufs < AudioAnalysisSnapshot.MinLufs)
        {
            return AudioAnalysisSnapshot.MinLufs;
        }

        return lufs;
    }

    /// <inheritdoc />
    public (double FrequencyHz, string NoteName) CalculateDominantFrequency(
        ReadOnlySpan<double> fftMagnitudes,
        int sampleRate)
    {
        int binCount = fftMagnitudes.Length;
        if (binCount < 2 || sampleRate <= 0)
        {
            return (0.0, string.Empty);
        }

        int peakBin = -1;
        double maxMag = FftSilenceThreshold;

        // DC ビン (0) は除外し、ナイキスト未満のビンからピークを探索
        for (int i = 1; i < binCount; i++)
        {
            double mag = fftMagnitudes[i];
            if (double.IsFinite(mag) && mag > maxMag)
            {
                maxMag = mag;
                peakBin = i;
            }
        }

        if (peakBin < 1)
        {
            return (0.0, string.Empty);
        }

        double delta = 0.0;
        if (peakBin > 1 && peakBin < binCount - 1)
        {
            double alpha = SanitizeNonNegative(fftMagnitudes[peakBin - 1]);
            double beta = maxMag;
            double gamma = SanitizeNonNegative(fftMagnitudes[peakBin + 1]);
            double denom = alpha - (2.0 * beta) + gamma;
            if (Math.Abs(denom) > 1e-12)
            {
                delta = Math.Clamp(0.5 * (alpha - gamma) / denom, -0.5, 0.5);
            }
        }

        double binWidth = (double)sampleRate / (binCount * 2);
        double frequencyHz = (peakBin + delta) * binWidth;
        if (!double.IsFinite(frequencyHz) || frequencyHz <= 0.0)
        {
            return (0.0, string.Empty);
        }

        return (frequencyHz, FrequencyToNoteName(frequencyHz));
    }

    /// <inheritdoc />
    public (double SpectralCentroidHz, double LowBandRatio, double MidBandRatio, double HighBandRatio) CalculateSpectralFeatures(
        ReadOnlySpan<double> fftMagnitudes,
        int sampleRate)
    {
        int binCount = fftMagnitudes.Length;
        if (binCount < 2 || sampleRate <= 0)
        {
            return (0.0, 0.0, 0.0, 0.0);
        }

        double binWidth = (double)sampleRate / (binCount * 2);
        double weightedFreqSum = 0.0;
        double magnitudeSum = 0.0;
        double lowEnergy = 0.0;
        double midEnergy = 0.0;
        double highEnergy = 0.0;

        for (int i = 1; i < binCount; i++)
        {
            double mag = SanitizeNonNegative(fftMagnitudes[i]);
            if (mag <= 0.0)
            {
                continue;
            }

            double freq = i * binWidth;
            weightedFreqSum += freq * mag;
            magnitudeSum += mag;

            double energy = mag * mag;
            if (freq < LowMidBoundaryHz)
            {
                lowEnergy += energy;
            }
            else if (freq < MidHighBoundaryHz)
            {
                midEnergy += energy;
            }
            else
            {
                highEnergy += energy;
            }
        }

        double centroidHz = magnitudeSum > 1e-12 ? weightedFreqSum / magnitudeSum : 0.0;
        double totalEnergy = lowEnergy + midEnergy + highEnergy;
        if (totalEnergy <= 1e-18 || !double.IsFinite(totalEnergy))
        {
            return (Sanitize(centroidHz, 0.0), 0.0, 0.0, 0.0);
        }

        return (
            Sanitize(centroidHz, 0.0),
            Math.Clamp(lowEnergy / totalEnergy, 0.0, 1.0),
            Math.Clamp(midEnergy / totalEnergy, 0.0, 1.0),
            Math.Clamp(highEnergy / totalEnergy, 0.0, 1.0));
    }

    /// <summary>
    /// 周波数（Hz）を 12 平均律の音階名（A4 = 440Hz）へ変換します
    /// </summary>
    /// <param name="frequencyHz">対象周波数（Hz）</param>
    /// <returns>音階名（例: "A4"）。範囲外または無効値の場合は空文字</returns>
    public static string FrequencyToNoteName(double frequencyHz)
    {
        if (!double.IsFinite(frequencyHz) || frequencyHz < MinNoteFrequencyHz || frequencyHz > MaxNoteFrequencyHz)
        {
            return string.Empty;
        }

        int midiNote = (int)Math.Round(69.0 + (12.0 * Math.Log2(frequencyHz / 440.0)));
        if ((uint)midiNote < (uint)MidiNoteTable.Length)
        {
            return MidiNoteTable[midiNote];
        }

        return string.Empty;
    }

    private static string[] CreateMidiNoteTable()
    {
        var table = new string[128];
        for (int midi = 0; midi < table.Length; midi++)
        {
            int noteIndex = midi % 12;
            int octave = (midi / 12) - 1;
            table[midi] = $"{NoteNames[noteIndex]}{octave}";
        }

        return table;
    }

    private static double LinearToDb(double linearAmplitude)
    {
        if (!double.IsFinite(linearAmplitude) || linearAmplitude <= LinearSilenceThreshold)
        {
            return AudioAnalysisSnapshot.MinLevelDb;
        }

        double db = 20.0 * Math.Log10(linearAmplitude);
        return double.IsFinite(db) ? Math.Max(AudioAnalysisSnapshot.MinLevelDb, db) : AudioAnalysisSnapshot.MinLevelDb;
    }

    private static double Sanitize(double value, double fallback)
    {
        return double.IsFinite(value) ? value : fallback;
    }

    private static double SanitizeNonNegative(double value)
    {
        return double.IsFinite(value) && value > 0.0 ? value : 0.0;
    }

    private static BiquadCoefficients CreateKWeightingShelf(int sampleRate)
    {
        // ITU-R BS.1770-4 Stage 1 Pre-filter (High-shelf +4 dB around 1681.97 Hz)
        const double f0 = 1681.974450955533;
        const double gainDb = 3.999843853973347;
        const double q = 0.7071752369554196;

        double k = Math.Tan(Math.PI * Math.Min(f0, sampleRate * 0.45) / sampleRate);
        double vh = Math.Pow(10.0, gainDb / 20.0);
        double vb = Math.Pow(vh, 0.4996667741545416);
        double a0 = 1.0 + (k / q) + (k * k);

        double b0 = (vh + (vb * k / q) + (k * k)) / a0;
        double b1 = (2.0 * ((k * k) - vh)) / a0;
        double b2 = (vh - (vb * k / q) + (k * k)) / a0;
        double a1 = (2.0 * ((k * k) - 1.0)) / a0;
        double a2 = (1.0 - (k / q) + (k * k)) / a0;

        return new BiquadCoefficients(b0, b1, b2, a1, a2);
    }

    private static BiquadCoefficients CreateKWeightingHighPass(int sampleRate)
    {
        // ITU-R BS.1770-4 Stage 2 RLB weighting (High-pass around 38.135 Hz)
        const double f0 = 38.13547087602444;
        const double q = 0.5003270373238773;

        double k = Math.Tan(Math.PI * Math.Min(f0, sampleRate * 0.45) / sampleRate);
        double a0 = 1.0 + (k / q) + (k * k);

        double b0 = 1.0 / a0;
        double b1 = -2.0 / a0;
        double b2 = 1.0 / a0;
        double a1 = (2.0 * ((k * k) - 1.0)) / a0;
        double a2 = (1.0 - (k / q) + (k * k)) / a0;

        return new BiquadCoefficients(b0, b1, b2, a1, a2);
    }

    private static double ComputeFilteredMeanSquare(
        ReadOnlySpan<float> samples,
        BiquadCoefficients stage1,
        BiquadCoefficients stage2)
    {
        double z11 = 0.0;
        double z12 = 0.0;
        double z21 = 0.0;
        double z22 = 0.0;
        double sumSq = 0.0;

        for (int i = 0; i < samples.Length; i++)
        {
            double x = samples[i];
            if (!double.IsFinite(x))
            {
                x = 0.0;
            }

            // Direct Form II Transposed - Stage 1
            double y1 = (stage1.B0 * x) + z11;
            z11 = (stage1.B1 * x) - (stage1.A1 * y1) + z12;
            z12 = (stage1.B2 * x) - (stage1.A2 * y1);

            // Direct Form II Transposed - Stage 2
            double y2 = (stage2.B0 * y1) + z21;
            z21 = (stage2.B1 * y1) - (stage2.A1 * y2) + z22;
            z22 = (stage2.B2 * y1) - (stage2.A2 * y2);

            sumSq += y2 * y2;
        }

        return sumSq / samples.Length;
    }
}
