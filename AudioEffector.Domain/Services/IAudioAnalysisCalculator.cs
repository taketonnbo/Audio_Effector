using System;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Services;

/// <summary>
/// ステレオ時間領域波形およびFFT振幅配列から位相相関・ダイナミクス・LUFS・支配周波数・スペクトル特徴量を算出するドメインサービスインターフェース
/// </summary>
public interface IAudioAnalysisCalculator
{
    /// <summary>
    /// L/R 時間領域波形および FFT 振幅配列からすべての高度オーディオ解析指標を一括算出します（ゼロアロケーション）
    /// </summary>
    /// <param name="leftSamples">左チャネルの時間領域サンプル列</param>
    /// <param name="rightSamples">右チャネルの時間領域サンプル列</param>
    /// <param name="fftMagnitudes">ナイキスト周波数までの FFT 振幅配列</param>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <returns>算出された高度オーディオ解析スナップショット</returns>
    AudioAnalysisSnapshot Analyze(
        ReadOnlySpan<float> leftSamples,
        ReadOnlySpan<float> rightSamples,
        ReadOnlySpan<double> fftMagnitudes,
        int sampleRate);

    /// <summary>
    /// L/R 時間領域波形からピアソン相関ベースの位相相関値（-1.0 ～ +1.0）を算出します
    /// </summary>
    /// <param name="leftSamples">左チャネルの時間領域サンプル列</param>
    /// <param name="rightSamples">右チャネルの時間領域サンプル列</param>
    /// <returns>位相相関値（-1.0 ～ +1.0、無音時は 0.0）</returns>
    double CalculatePhaseCorrelation(
        ReadOnlySpan<float> leftSamples,
        ReadOnlySpan<float> rightSamples);

    /// <summary>
    /// L/R 時間領域波形から簡易 K-weighting を適用した Momentary LUFS を算出します
    /// </summary>
    /// <param name="leftSamples">左チャネルの時間領域サンプル列</param>
    /// <param name="rightSamples">右チャネルの時間領域サンプル列</param>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <returns>Momentary LUFS（無音時は -70.0 以下でクランプ）</returns>
    double CalculateMomentaryLufs(
        ReadOnlySpan<float> leftSamples,
        ReadOnlySpan<float> rightSamples,
        int sampleRate);

    /// <summary>
    /// FFT 振幅配列から二次補間付き支配周波数（Hz）と 12 平均律音階名（例: A4）を算出します
    /// </summary>
    /// <param name="fftMagnitudes">ナイキスト周波数までの FFT 振幅配列</param>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <returns>支配周波数（Hz）と音階名のタプル</returns>
    (double FrequencyHz, string NoteName) CalculateDominantFrequency(
        ReadOnlySpan<double> fftMagnitudes,
        int sampleRate);

    /// <summary>
    /// FFT 振幅配列からスペクトル重心（Hz）および 3 帯域（Low / Mid / High）のエネルギー比率を算出します
    /// </summary>
    /// <param name="fftMagnitudes">ナイキスト周波数までの FFT 振幅配列</param>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <returns>スペクトル重心および低・中・高域のエネルギー比率タプル</returns>
    (double SpectralCentroidHz, double LowBandRatio, double MidBandRatio, double HighBandRatio) CalculateSpectralFeatures(
        ReadOnlySpan<double> fftMagnitudes,
        int sampleRate);
}
