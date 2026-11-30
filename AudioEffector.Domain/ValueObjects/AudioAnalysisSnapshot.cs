namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// ステレオ波形およびFFT振幅から算出されるリアルタイム高度オーディオ解析結果の不変スナップショット
/// </summary>
public readonly record struct AudioAnalysisSnapshot
{
    /// <summary>
    /// 無音時のレベルフロア値（dBFS）
    /// </summary>
    public const double MinLevelDb = -100.0;

    /// <summary>
    /// 無音時の Momentary LUFS フロア値（LUFS）
    /// </summary>
    public const double MinLufs = -70.0;

    /// <summary>
    /// 無音・未再生時の既定スナップショット
    /// </summary>
    public static AudioAnalysisSnapshot Empty { get; } = new(
        peakLeftDb: MinLevelDb,
        peakRightDb: MinLevelDb,
        rmsLeftDb: MinLevelDb,
        rmsRightDb: MinLevelDb,
        crestFactorDb: 0.0,
        phaseCorrelation: 0.0,
        momentaryLufs: MinLufs,
        dominantFrequencyHz: 0.0,
        dominantNoteName: string.Empty,
        spectralCentroidHz: 0.0,
        lowBandRatio: 0.0,
        midBandRatio: 0.0,
        highBandRatio: 0.0);

    /// <summary>
    /// 左チャネルのピークレベル（dBFS）
    /// </summary>
    public double PeakLeftDb { get; init; }

    /// <summary>
    /// 右チャネルのピークレベル（dBFS）
    /// </summary>
    public double PeakRightDb { get; init; }

    /// <summary>
    /// 左チャネルのRMSレベル（dBFS）
    /// </summary>
    public double RmsLeftDb { get; init; }

    /// <summary>
    /// 右チャネルのRMSレベル（dBFS）
    /// </summary>
    public double RmsRightDb { get; init; }

    /// <summary>
    /// クレストファクター（Peak - RMS、単位: dB）
    /// </summary>
    public double CrestFactorDb { get; init; }

    /// <summary>
    /// ステレオ位相相関値（-1.0 ～ +1.0、無音時は 0.0）
    /// </summary>
    public double PhaseCorrelation { get; init; }

    /// <summary>
    /// 簡易K-weightingによる Momentary LUFS（無音時は -70.0 以下でクランプ）
    /// </summary>
    public double MomentaryLufs { get; init; }

    /// <summary>
    /// 二次補間付きピークビンから算出した支配周波数（Hz、無音時は 0.0）
    /// </summary>
    public double DominantFrequencyHz { get; init; }

    /// <summary>
    /// 支配周波数に対応する12平均律音階名（例: "A4"、無音・範囲外時は空文字）
    /// </summary>
    public string DominantNoteName { get; init; }

    /// <summary>
    /// スペクトル重心（Hz、無音時は 0.0）
    /// </summary>
    public double SpectralCentroidHz { get; init; }

    /// <summary>
    /// 低域（250Hz未満）のエネルギー比率（0.0 ～ 1.0）
    /// </summary>
    public double LowBandRatio { get; init; }

    /// <summary>
    /// 中域（250Hz以上2.5kHz未満）のエネルギー比率（0.0 ～ 1.0）
    /// </summary>
    public double MidBandRatio { get; init; }

    /// <summary>
    /// 高域（2.5kHz以上）のエネルギー比率（0.0 ～ 1.0）
    /// </summary>
    public double HighBandRatio { get; init; }

    /// <summary>
    /// AudioAnalysisSnapshot の新しいインスタンスを初期化します
    /// </summary>
    /// <param name="peakLeftDb">左チャネルピークレベル（dBFS）</param>
    /// <param name="peakRightDb">右チャネルピークレベル（dBFS）</param>
    /// <param name="rmsLeftDb">左チャネルRMSレベル（dBFS）</param>
    /// <param name="rmsRightDb">右チャネルRMSレベル（dBFS）</param>
    /// <param name="crestFactorDb">クレストファクター（dB）</param>
    /// <param name="phaseCorrelation">ステレオ位相相関値（-1.0 ～ +1.0）</param>
    /// <param name="momentaryLufs">Momentary LUFS</param>
    /// <param name="dominantFrequencyHz">支配周波数（Hz）</param>
    /// <param name="dominantNoteName">12平均律音階名</param>
    /// <param name="spectralCentroidHz">スペクトル重心（Hz）</param>
    /// <param name="lowBandRatio">低域エネルギー比率</param>
    /// <param name="midBandRatio">中域エネルギー比率</param>
    /// <param name="highBandRatio">高域エネルギー比率</param>
    public AudioAnalysisSnapshot(
        double peakLeftDb,
        double peakRightDb,
        double rmsLeftDb,
        double rmsRightDb,
        double crestFactorDb,
        double phaseCorrelation,
        double momentaryLufs,
        double dominantFrequencyHz,
        string dominantNoteName,
        double spectralCentroidHz,
        double lowBandRatio,
        double midBandRatio,
        double highBandRatio)
    {
        PeakLeftDb = peakLeftDb;
        PeakRightDb = peakRightDb;
        RmsLeftDb = rmsLeftDb;
        RmsRightDb = rmsRightDb;
        CrestFactorDb = crestFactorDb;
        PhaseCorrelation = phaseCorrelation;
        MomentaryLufs = momentaryLufs;
        DominantFrequencyHz = dominantFrequencyHz;
        DominantNoteName = dominantNoteName ?? string.Empty;
        SpectralCentroidHz = spectralCentroidHz;
        LowBandRatio = lowBandRatio;
        MidBandRatio = midBandRatio;
        HighBandRatio = highBandRatio;
    }
}
