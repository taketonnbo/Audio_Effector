using System;
using System.Threading;

namespace AudioEffector.Domain.Services;

/// <summary>
/// FFT解析データから対数周波数分割およびチルト補正を適用してスペクトラムバー振幅を計算するドメインサービス
/// </summary>
public class SpectrumCalculator : ISpectrumCalculator
{
    private sealed class BandTable
    {
        public int FftBinCount { get; }
        public int SampleRate { get; }
        public int BarCount { get; }
        public double BassScale { get; }
        public double MidScale { get; }
        public double TrebleScale { get; }
        public double TrebleTiltDb { get; }
        public int[] BinStarts { get; }
        public int[] BinEnds { get; }
        public double[] TrebleTilts { get; }
        public double[] BandMultipliers { get; }

        public BandTable(
            int fftBinCount,
            int sampleRate,
            int barCount,
            double bassScale,
            double midScale,
            double trebleScale,
            double trebleTiltDb)
        {
            FftBinCount = fftBinCount;
            SampleRate = sampleRate;
            BarCount = barCount;
            BassScale = bassScale;
            MidScale = midScale;
            TrebleScale = trebleScale;
            TrebleTiltDb = trebleTiltDb;

            BinStarts = new int[barCount];
            BinEnds = new int[barCount];
            TrebleTilts = new double[barCount];
            BandMultipliers = new double[barCount];

            int fftLength = fftBinCount * 2;
            double binWidth = (double)sampleRate / fftLength;
            double minFreq = MIN_FREQUENCY_HZ;
            double maxFreq = Math.Min(MAX_FREQUENCY_HZ, sampleRate / 2.0);

            for (int i = 0; i < barCount; i++)
            {
                double fStart = minFreq * Math.Pow(maxFreq / minFreq, (double)i / barCount);
                double fEnd = minFreq * Math.Pow(maxFreq / minFreq, (double)(i + 1) / barCount);

                int binStart = (int)Math.Floor(fStart / binWidth);
                int binEnd = (int)Math.Ceiling(fEnd / binWidth);

                binStart = Math.Clamp(binStart, 0, fftBinCount - 1);
                binEnd = Math.Clamp(binEnd, binStart, fftBinCount - 1);

                BinStarts[i] = binStart;
                BinEnds[i] = binEnd;

                double centerFreq = Math.Sqrt(fStart * fEnd);
                TrebleTilts[i] = centerFreq > 250.0 ? Math.Log2(centerFreq / 250.0) * trebleTiltDb : 0.0;

                if (centerFreq < 250.0)
                {
                    double bassRatio = Math.Min(1.0, centerFreq / 250.0);
                    BandMultipliers[i] = 0.45 + ((bassScale - 0.45) * bassRatio);
                }
                else if (centerFreq < 2500.0)
                {
                    BandMultipliers[i] = midScale;
                }
                else
                {
                    double trebleRatio = Math.Min(1.0, (centerFreq - 2500.0) / 12000.0);
                    BandMultipliers[i] = midScale + ((trebleScale - midScale) * Math.Pow(trebleRatio, 0.85));
                }
            }
        }

        public bool Matches(
            int fftBinCount,
            int sampleRate,
            int barCount,
            double bassScale,
            double midScale,
            double trebleScale,
            double trebleTiltDb)
        {
            return FftBinCount == fftBinCount
                && SampleRate == sampleRate
                && BarCount == barCount
                && BassScale.Equals(bassScale)
                && MidScale.Equals(midScale)
                && TrebleScale.Equals(trebleScale)
                && TrebleTiltDb.Equals(trebleTiltDb);
        }
    }

    private BandTable? _cachedTable;
    /// <summary>
    /// デフォルトバー本数
    /// </summary>
    public const int DEFAULT_BAR_COUNT = 64;

    /// <summary>
    /// 最低周波数（Hz）
    /// </summary>
    public const double MIN_FREQUENCY_HZ = 20.0;

    /// <summary>
    /// 最高周波数（Hz）
    /// </summary>
    public const double MAX_FREQUENCY_HZ = 20000.0;

    /// <summary>
    /// 低音域基準スケーリング係数
    /// </summary>
    public const double DEFAULT_BASS_SCALE = 0.55;

    /// <summary>
    /// 中音域基準スケーリング係数
    /// </summary>
    public const double DEFAULT_MID_SCALE = 1.0;

    /// <summary>
    /// 高音域基準スケーリング係数
    /// </summary>
    public const double DEFAULT_TREBLE_SCALE = 2.4;

    /// <summary>
    /// 高音域チルト補正値（dB）
    /// </summary>
    public const double DEFAULT_TREBLE_TILT_DB = 8.5;

    /// <summary>
    /// デシベル変換時のフロア閾値（dB）
    /// </summary>
    public const double DB_FLOOR_THRESHOLD = 65.0;

    /// <summary>
    /// FFT振幅配列から指定本数のスペクトラムバー振幅値を計算します
    /// </summary>
    /// <param name="fftMagnitudes">FFTの各ビンの振幅（大きさ）配列</param>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <param name="barCount">出力スペクトラムバー本数</param>
    /// <param name="sensitivity">感度係数</param>
    /// <param name="bassScale">低音域スケーリング係数</param>
    /// <param name="midScale">中音域スケーリング係数</param>
    /// <param name="trebleScale">高音域スケーリング係数</param>
    /// <param name="trebleTiltDb">高音域チルト補正（dB/octave）</param>
    /// <returns>計算されたバー振幅値配列（0.0以上）</returns>
    public double[] CalculateBars(
        ReadOnlySpan<double> fftMagnitudes,
        int sampleRate,
        int barCount = DEFAULT_BAR_COUNT,
        double sensitivity = 1.0,
        double bassScale = DEFAULT_BASS_SCALE,
        double midScale = DEFAULT_MID_SCALE,
        double trebleScale = DEFAULT_TREBLE_SCALE,
        double trebleTiltDb = DEFAULT_TREBLE_TILT_DB)
    {
        if (barCount <= 0)
        {
            return Array.Empty<double>();
        }

        var result = new double[barCount];
        CalculateBars(
            fftMagnitudes,
            result,
            sampleRate,
            sensitivity,
            bassScale,
            midScale,
            trebleScale,
            trebleTiltDb);
        return result;
    }

    /// <summary>
    /// FFT振幅配列からスペクトラムバー振幅値を計算し、事前確保された出力バッファへ書き込みます（ゼロアロケーション）
    /// </summary>
    /// <param name="fftMagnitudes">FFTの各ビンの振幅（大きさ）配列</param>
    /// <param name="destination">出力先のバー振幅バッファ</param>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <param name="sensitivity">感度係数</param>
    /// <param name="bassScale">低音域スケーリング係数</param>
    /// <param name="midScale">中音域スケーリング係数</param>
    /// <param name="trebleScale">高音域スケーリング係数</param>
    /// <param name="trebleTiltDb">高音域チルト補正（dB/octave）</param>
    public void CalculateBars(
        ReadOnlySpan<double> fftMagnitudes,
        Span<double> destination,
        int sampleRate,
        double sensitivity = 1.0,
        double bassScale = DEFAULT_BASS_SCALE,
        double midScale = DEFAULT_MID_SCALE,
        double trebleScale = DEFAULT_TREBLE_SCALE,
        double trebleTiltDb = DEFAULT_TREBLE_TILT_DB)
    {
        int barCount = destination.Length;
        if (barCount == 0)
        {
            return;
        }

        if (fftMagnitudes.Length == 0 || sampleRate <= 0)
        {
            destination.Clear();
            return;
        }

        BandTable table = GetOrCreateBandTable(
            fftMagnitudes.Length,
            sampleRate,
            barCount,
            bassScale,
            midScale,
            trebleScale,
            trebleTiltDb);

        int[] binStarts = table.BinStarts;
        int[] binEnds = table.BinEnds;
        double[] trebleTilts = table.TrebleTilts;
        double[] bandMultipliers = table.BandMultipliers;

        for (int i = 0; i < barCount; i++)
        {
            int binStart = binStarts[i];
            int binEnd = binEnds[i];

            double maxMag = 0.0;
            for (int b = binStart; b <= binEnd; b++)
            {
                double mag = fftMagnitudes[b];
                if (mag > maxMag)
                {
                    maxMag = mag;
                }
            }

            if (maxMag <= 1e-7)
            {
                destination[i] = 0.0;
                continue;
            }

            double db = 20.0 * Math.Log10(maxMag);
            if (db <= -DB_FLOOR_THRESHOLD)
            {
                destination[i] = 0.0;
                continue;
            }

            double adjustedDb = db + DB_FLOOR_THRESHOLD + trebleTilts[i];
            double val = Math.Max(0.0, adjustedDb) * sensitivity * bandMultipliers[i];

            if (double.IsNaN(val) || double.IsInfinity(val))
            {
                val = 0.0;
            }

            destination[i] = val;
        }
    }

    private BandTable GetOrCreateBandTable(
        int fftBinCount,
        int sampleRate,
        int barCount,
        double bassScale,
        double midScale,
        double trebleScale,
        double trebleTiltDb)
    {
        BandTable? table = Volatile.Read(ref _cachedTable);
        if (table is not null && table.Matches(
                fftBinCount,
                sampleRate,
                barCount,
                bassScale,
                midScale,
                trebleScale,
                trebleTiltDb))
        {
            return table;
        }

        var created = new BandTable(
            fftBinCount,
            sampleRate,
            barCount,
            bassScale,
            midScale,
            trebleScale,
            trebleTiltDb);
        Volatile.Write(ref _cachedTable, created);
        return created;
    }
}
