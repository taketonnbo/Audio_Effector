using System;

namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// 再生中の音源フォーマット・DSP処理状態・出力デバイス経路・リアルタイムテレメトリ（GR/クリップ数）を保持する不変スナップショット
/// </summary>
public sealed record AudioSignalPathInfo
{
    private const float ZeroGainEpsilon = 1e-4f;

    /// <summary>
    /// 未再生・停止時の空スナップショット
    /// </summary>
    public static AudioSignalPathInfo Empty { get; } = new(
        sourceFormatLabel: string.Empty,
        sourceSampleRate: 0,
        sourceBitDepth: 0,
        sourceChannels: 0,
        bitrateKbps: 0,
        isResampled: false,
        dspSampleRate: 0,
        isEqualizerActive: false,
        equalizerPreampDb: 0.0f,
        isLimiterEnabled: false,
        isPeakNormalizationActive: false,
        outputModeLabel: string.Empty,
        outputDeviceName: string.Empty,
        outputSampleRate: 0,
        outputLatencyMs: 0,
        isBitExact: false,
        limiterGainReductionDb: 0.0f,
        clipCount: 0L);

    /// <summary>
    /// 音源フォーマットの表示ラベル（例: "FLAC 96k/24b", "DSD128"）
    /// </summary>
    public string SourceFormatLabel { get; init; }

    /// <summary>
    /// 音源のサンプリングレート（Hz）
    /// </summary>
    public int SourceSampleRate { get; init; }

    /// <summary>
    /// 音源のビット深度（bit）
    /// </summary>
    public int SourceBitDepth { get; init; }

    /// <summary>
    /// 音源のチャネル数
    /// </summary>
    public int SourceChannels { get; init; }

    /// <summary>
    /// 音源のビットレート（kbps）
    /// </summary>
    public int BitrateKbps { get; init; }

    /// <summary>
    /// DSP パイプライン内でリサンプリングが行われているかどうか
    /// </summary>
    public bool IsResampled { get; init; }

    /// <summary>
    /// DSP 処理時のサンプリングレート（Hz）
    /// </summary>
    public int DspSampleRate { get; init; }

    /// <summary>
    /// イコライザーが有効かつフラット以外のゲインが適用されているかどうか
    /// </summary>
    public bool IsEqualizerActive { get; init; }

    /// <summary>
    /// イコライザーのプリアンプゲイン（dB）
    /// </summary>
    public float EqualizerPreampDb { get; init; }

    /// <summary>
    /// ソフトリミッターが有効かどうか
    /// </summary>
    public bool IsLimiterEnabled { get; init; }

    /// <summary>
    /// ピークノーマライズが有効かどうか
    /// </summary>
    public bool IsPeakNormalizationActive { get; init; }

    /// <summary>
    /// 出力モードの表示ラベル（例: "WASAPI Exclusive", "WASAPI Shared", "WASAPI DoP", "WaveOut"）
    /// </summary>
    public string OutputModeLabel { get; init; }

    /// <summary>
    /// 出力デバイス名
    /// </summary>
    public string OutputDeviceName { get; init; }

    /// <summary>
    /// 出力サンプリングレート（Hz）
    /// </summary>
    public int OutputSampleRate { get; init; }

    /// <summary>
    /// 出力バッファレイテンシ（ミリ秒）
    /// </summary>
    public int OutputLatencyMs { get; init; }

    /// <summary>
    /// ビットパーフェクト（排他/DoP・リサンプリング無し・DSPバイパス等）経路で再生されているかどうか
    /// </summary>
    public bool IsBitExact { get; init; }

    /// <summary>
    /// ソフトリミッターの最新ゲインリダクション量（dB、通常 0.0f 以下）
    /// </summary>
    public float LimiterGainReductionDb { get; init; }

    /// <summary>
    /// 0 dBFS（絶対振幅 1.0f）超過の累計クリップ回数
    /// </summary>
    public long ClipCount { get; init; }

    /// <summary>
    /// AudioSignalPathInfo の新しいインスタンスを初期化します
    /// </summary>
    /// <param name="sourceFormatLabel">音源フォーマットラベル</param>
    /// <param name="sourceSampleRate">音源サンプリングレート（Hz）</param>
    /// <param name="sourceBitDepth">音源ビット深度（bit）</param>
    /// <param name="sourceChannels">音源チャネル数</param>
    /// <param name="bitrateKbps">ビットレート（kbps）</param>
    /// <param name="isResampled">リサンプリング有無</param>
    /// <param name="dspSampleRate">DSP サンプリングレート（Hz）</param>
    /// <param name="isEqualizerActive">イコライザー実効有効状態</param>
    /// <param name="equalizerPreampDb">プリアンプゲイン（dB）</param>
    /// <param name="isLimiterEnabled">ソフトリミッター有効状態</param>
    /// <param name="isPeakNormalizationActive">ピークノーマライズ有効状態</param>
    /// <param name="outputModeLabel">出力モードラベル</param>
    /// <param name="outputDeviceName">出力デバイス名</param>
    /// <param name="outputSampleRate">出力サンプリングレート（Hz）</param>
    /// <param name="outputLatencyMs">出力レイテンシ（ms）</param>
    /// <param name="isBitExact">ビットパーフェクト判定</param>
    /// <param name="limiterGainReductionDb">リミッターゲインリダクション（dB）</param>
    /// <param name="clipCount">クリップ回数</param>
    public AudioSignalPathInfo(
        string sourceFormatLabel,
        int sourceSampleRate,
        int sourceBitDepth,
        int sourceChannels,
        int bitrateKbps,
        bool isResampled,
        int dspSampleRate,
        bool isEqualizerActive,
        float equalizerPreampDb,
        bool isLimiterEnabled,
        bool isPeakNormalizationActive,
        string outputModeLabel,
        string outputDeviceName,
        int outputSampleRate,
        int outputLatencyMs,
        bool isBitExact,
        float limiterGainReductionDb,
        long clipCount)
    {
        SourceFormatLabel = sourceFormatLabel ?? string.Empty;
        SourceSampleRate = Math.Max(0, sourceSampleRate);
        SourceBitDepth = Math.Max(0, sourceBitDepth);
        SourceChannels = Math.Max(0, sourceChannels);
        BitrateKbps = Math.Max(0, bitrateKbps);
        IsResampled = isResampled;
        DspSampleRate = Math.Max(0, dspSampleRate);
        IsEqualizerActive = isEqualizerActive;
        EqualizerPreampDb = float.IsFinite(equalizerPreampDb) ? equalizerPreampDb : 0.0f;
        IsLimiterEnabled = isLimiterEnabled;
        IsPeakNormalizationActive = isPeakNormalizationActive;
        OutputModeLabel = outputModeLabel ?? string.Empty;
        OutputDeviceName = outputDeviceName ?? string.Empty;
        OutputSampleRate = Math.Max(0, outputSampleRate);
        OutputLatencyMs = Math.Max(0, outputLatencyMs);
        IsBitExact = isBitExact;
        LimiterGainReductionDb = float.IsFinite(limiterGainReductionDb) ? Math.Min(0.0f, limiterGainReductionDb) : 0.0f;
        ClipCount = Math.Max(0L, clipCount);
    }

    /// <summary>
    /// 現在の出力方式および DSP 状態からビットパーフェクト（Bit-Exact）経路かどうかを判定します
    /// </summary>
    /// <param name="isDoP">DoP (DSD over PCM) ネイティブ出力がアクティブかどうか</param>
    /// <param name="isWasapiExclusive">WASAPI 排他モード出力がアクティブかどうか</param>
    /// <param name="isResampled">リサンプリングが行われているかどうか</param>
    /// <param name="isEqualizerActive">イコライザーがアクティブかどうか</param>
    /// <param name="equalizerPreampDb">プリアンプゲイン（dB）</param>
    /// <param name="isLimiterEnabled">ソフトリミッターが有効かどうか</param>
    /// <param name="isPeakNormalizationActive">ピークノーマライズが有効かどうか</param>
    /// <returns>ビットパーフェクト経路であれば <see langword="true"/></returns>
    public static bool EvaluateBitExact(
        bool isDoP,
        bool isWasapiExclusive,
        bool isResampled,
        bool isEqualizerActive,
        float equalizerPreampDb,
        bool isLimiterEnabled,
        bool isPeakNormalizationActive)
    {
        if (isDoP)
        {
            return isWasapiExclusive;
        }

        return isWasapiExclusive
            && !isResampled
            && !isEqualizerActive
            && MathF.Abs(equalizerPreampDb) < ZeroGainEpsilon
            && !isLimiterEnabled
            && !isPeakNormalizationActive;
    }
}
