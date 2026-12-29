using System;
using System.Threading;
using NAudio.Dsp;
using NAudio.Wave;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// NAudioのISampleProviderを実装し、10バンドBiQuadフィルターによるイコライザー処理を行うDSPクラス。
/// 全バンド0dB（フラット）時は完全バイパスし、部分有効時は非ゼロゲインのバンドのみをジャグ配列で処理します。
/// </summary>
public class EqualizerDsp : ISampleProvider
{
    /// <summary>
    /// 0dB（フラット）とみなすゲイン閾値（dB）
    /// </summary>
    public const float GAIN_EPSILON = 1e-4f;

    /// <summary>
    /// プリアンプゲインの下限値（dB）
    /// </summary>
    public const float MIN_PREAMP_DB = -12.0f;

    /// <summary>
    /// プリアンプゲインの上限値（dB）
    /// </summary>
    public const float MAX_PREAMP_DB = 12.0f;

    /// <summary>
    /// ソフトリミッターが動作を開始する振幅閾値（リニア振幅）
    /// </summary>
    public const float LIMITER_THRESHOLD = 0.9f;

    private const float BIQUAD_Q = 0.8f;

    private readonly ISampleProvider _source;
    private readonly BiQuadFilter[][] _filters;
    private readonly float[] _frequencies;
    private readonly int[] _activeBands;
    private readonly object _gainLock = new();
    private readonly int _channels;
    private readonly int _bandCount;

    private float[] _gainSnapshot;
    private int _activeBandCount;
    private int _requestedVersion;
    private int _appliedVersion;
    private int _isEnabled = 1;
    private float _preampDb;
    private float _preampLinearGain = 1.0f;
    private int _isLimiterEnabled;
    private float _lastPeakLevel;
    private float _peakHoldLevel;
    private float _lastLimiterGainReductionDb;
    private float _limiterGainReductionHoldDb;
    private long _clipCount;

    /// <summary>
    /// 出力音声フォーマット
    /// </summary>
    public WaveFormat WaveFormat => _source.WaveFormat;

    /// <summary>
    /// イコライザー処理が有効かどうか（false の場合は入力サンプルをそのまま通過するバイパス動作）
    /// </summary>
    public bool IsEnabled
    {
        get => Volatile.Read(ref _isEnabled) != 0;
        set => Volatile.Write(ref _isEnabled, value ? 1 : 0);
    }

    /// <summary>
    /// 現在設定されているプリアンプゲイン（dB）
    /// </summary>
    public float PreampDb => Volatile.Read(ref _preampDb);

    /// <summary>
    /// ソフトリミッターが有効かどうか（true の場合は閾値超過サンプルを滑らかにソフトクリップ）
    /// </summary>
    public bool IsLimiterEnabled
    {
        get => Volatile.Read(ref _isLimiterEnabled) != 0;
        set => Volatile.Write(ref _isLimiterEnabled, value ? 1 : 0);
    }

    /// <summary>
    /// 直近の Read 処理で計測された出力最大絶対振幅（ロックフリー参照）
    /// </summary>
    public float LastPeakLevel => Volatile.Read(ref _lastPeakLevel);

    /// <summary>
    /// 直近の Read 処理でソフトリミッターが適用した最大ゲインリダクション量（dB、通常 0.0f 以下・ロックフリー参照）
    /// </summary>
    public float LastLimiterGainReductionDb => Volatile.Read(ref _lastLimiterGainReductionDb);

    /// <summary>
    /// 出力サンプルの絶対振幅が 1.0f（0 dBFS）を超過した累計クリップ回数（ロックフリー参照）
    /// </summary>
    public long ClipCount => Interlocked.Read(ref _clipCount);

    /// <summary>
    /// 現在の適用済みフィルタ状態がバイパス状態（無効、または全バンド0dB・プリアンプ0dB・リミッターOFF）かどうか
    /// </summary>
    public bool IsBypassed =>
        !IsEnabled ||
        (Volatile.Read(ref _activeBandCount) == 0 &&
         MathF.Abs(Volatile.Read(ref _preampDb)) < GAIN_EPSILON &&
         !IsLimiterEnabled);

    /// <summary>
    /// イコライザーDSPを初期化します
    /// </summary>
    /// <param name="source">入力オーディオソース</param>
    /// <param name="frequencies">調整対象の周波数配列（Hz）</param>
    public EqualizerDsp(ISampleProvider source, float[] frequencies)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(frequencies);

        _source = source;
        _channels = source.WaveFormat.Channels;
        _bandCount = frequencies.Length;
        _frequencies = (float[])frequencies.Clone();
        _gainSnapshot = new float[_bandCount];
        _activeBands = new int[_bandCount];
        _filters = new BiQuadFilter[_channels][];

        CreateFilters();
        _activeBandCount = 0;
        _requestedVersion = 0;
        _appliedVersion = 0;
    }

    /// <summary>
    /// 指定されたバンドのゲイン（dB）をスレッド安全に更新します
    /// </summary>
    /// <param name="bandIndex">バンドインデックス</param>
    /// <param name="gainDb">ゲイン値（dB）</param>
    public void SetBandGain(int bandIndex, float gainDb)
    {
        if (bandIndex < 0 || bandIndex >= _bandCount || !float.IsFinite(gainDb))
        {
            return;
        }

        lock (_gainLock)
        {
            var next = (float[])_gainSnapshot.Clone();
            next[bandIndex] = gainDb;
            Volatile.Write(ref _gainSnapshot, next);
            Interlocked.Increment(ref _requestedVersion);
        }
    }

    /// <summary>
    /// 指定されたバンドのゲイン（dB）を更新します（SetBandGainの互換エイリアス）
    /// </summary>
    /// <param name="bandIndex">バンドインデックス（0〜9）</param>
    /// <param name="gain">ゲイン値（dB）</param>
    public void UpdateGain(int bandIndex, float gain) => SetBandGain(bandIndex, gain);

    /// <summary>
    /// 全バンドのゲイン（dB）をスレッド安全に一括更新します
    /// </summary>
    /// <param name="gainsDb">ゲイン配列</param>
    public void SetAllGains(float[] gainsDb)
    {
        ArgumentNullException.ThrowIfNull(gainsDb);

        lock (_gainLock)
        {
            var next = (float[])_gainSnapshot.Clone();
            int count = Math.Min(_bandCount, gainsDb.Length);
            for (int i = 0; i < count; i++)
            {
                if (float.IsFinite(gainsDb[i]))
                {
                    next[i] = gainsDb[i];
                }
            }

            Volatile.Write(ref _gainSnapshot, next);
            Interlocked.Increment(ref _requestedVersion);
        }
    }

    /// <summary>
    /// プリアンプゲイン（dB）をスレッド安全に設定します（-12.0dB〜+12.0dB）
    /// </summary>
    /// <param name="preampDb">プリアンプゲイン（dB）</param>
    public void SetPreampGain(float preampDb)
    {
        if (!float.IsFinite(preampDb))
        {
            return;
        }

        float clamped = Math.Clamp(preampDb, MIN_PREAMP_DB, MAX_PREAMP_DB);
        if (MathF.Abs(clamped) < GAIN_EPSILON)
        {
            clamped = 0.0f;
        }

        float linear = clamped == 0.0f ? 1.0f : MathF.Pow(10.0f, clamped / 20.0f);
        Volatile.Write(ref _preampDb, clamped);
        Volatile.Write(ref _preampLinearGain, linear);
    }

    /// <summary>
    /// 前回呼び出し以降に計測された最大出力ピーク振幅（リニア絶対値）を取得し、保持値をリセットします（ロックフリー）
    /// </summary>
    /// <returns>最大出力ピーク振幅（0.0 以上）</returns>
    public float ConsumePeakLevel()
    {
        return Interlocked.Exchange(ref _peakHoldLevel, 0.0f);
    }

    /// <summary>
    /// 前回呼び出し以降にソフトリミッターが適用した最大ゲインリダクション量（dB、0.0f 以下）を取得し、保持値をリセットします（ロックフリー）
    /// </summary>
    /// <returns>最大ゲインリダクション量（dB、未作動時は 0.0f）</returns>
    public float ConsumeLimiterGainReductionDb()
    {
        return Interlocked.Exchange(ref _limiterGainReductionHoldDb, 0.0f);
    }

    /// <summary>
    /// 累計クリップ回数カウンタを 0 にリセットします（ロックフリー）
    /// </summary>
    public void ResetClipCount()
    {
        Interlocked.Exchange(ref _clipCount, 0L);
    }

    private void RecordPeakLevel(float blockPeak)
    {
        Volatile.Write(ref _lastPeakLevel, blockPeak);

        float current = Volatile.Read(ref _peakHoldLevel);
        while (blockPeak > current)
        {
            float observed = Interlocked.CompareExchange(ref _peakHoldLevel, blockPeak, current);
            if (observed == current)
            {
                break;
            }

            current = observed;
        }
    }

    private void RecordLimiterGainReduction(float blockMinGrDb)
    {
        Volatile.Write(ref _lastLimiterGainReductionDb, blockMinGrDb);

        float current = Volatile.Read(ref _limiterGainReductionHoldDb);
        while (blockMinGrDb < current)
        {
            float observed = Interlocked.CompareExchange(ref _limiterGainReductionHoldDb, blockMinGrDb, current);
            if (observed == current)
            {
                break;
            }

            current = observed;
        }
    }

    private static float ApplySoftLimiter(float sample)
    {
        float abs = MathF.Abs(sample);
        if (abs <= LIMITER_THRESHOLD)
        {
            return sample;
        }

        const float headroom = 1.0f - LIMITER_THRESHOLD;
        float limited = LIMITER_THRESHOLD + headroom * MathF.Tanh((abs - LIMITER_THRESHOLD) / headroom);
        return MathF.CopySign(limited, sample);
    }

    private void CreateFilters()
    {
        int sampleRate = _source.WaveFormat.SampleRate;
        for (int ch = 0; ch < _channels; ch++)
        {
            _filters[ch] = new BiQuadFilter[_bandCount];
            for (int band = 0; band < _bandCount; band++)
            {
                _filters[ch][band] = BiQuadFilter.PeakingEQ(sampleRate, _frequencies[band], BIQUAD_Q, 0f);
            }
        }
    }

    private void UpdateFilters(int targetVersion)
    {
        int sampleRate = _source.WaveFormat.SampleRate;
        float[] gains = Volatile.Read(ref _gainSnapshot);

        int activeCount = 0;
        for (int band = 0; band < _bandCount; band++)
        {
            float gain = gains[band];
            bool isActive = MathF.Abs(gain) >= GAIN_EPSILON;
            if (isActive)
            {
                _activeBands[activeCount++] = band;
            }

            float effectiveGain = isActive ? gain : 0f;
            for (int ch = 0; ch < _channels; ch++)
            {
                _filters[ch][band].SetPeakingEq(sampleRate, _frequencies[band], BIQUAD_Q, effectiveGain);
            }
        }

        Volatile.Write(ref _activeBandCount, activeCount);
        _appliedVersion = targetVersion;
    }

    /// <summary>
    /// サンプルデータを読み込み、プリアンプ・有効なイコライザーフィルター・ソフトリミッターを適用します（無効時または全フラット時はバイパス）
    /// </summary>
    /// <param name="buffer">出力バッファ</param>
    /// <param name="offset">オフセット</param>
    /// <param name="count">読み込みサンプル数</param>
    /// <returns>読み込まれたサンプル数</returns>
    public int Read(float[] buffer, int offset, int count)
    {
        int samplesRead = _source.Read(buffer, offset, count);
        if (samplesRead <= 0)
        {
            return samplesRead;
        }

        int requestedVersion = Volatile.Read(ref _requestedVersion);
        if (requestedVersion != _appliedVersion)
        {
            UpdateFilters(requestedVersion);
        }

        bool enabled = IsEnabled;
        int activeCount = _activeBandCount;
        float preampLinear = Volatile.Read(ref _preampLinearGain);
        bool hasPreamp = preampLinear != 1.0f;
        bool limiterEnabled = IsLimiterEnabled;

        if (!enabled || _channels <= 0 || (activeCount == 0 && !hasPreamp && !limiterEnabled))
        {
            float bypassPeak = 0.0f;
            long bypassClips = 0;
            int end = offset + samplesRead;
            for (int i = offset; i < end; i++)
            {
                float abs = MathF.Abs(buffer[i]);
                if (abs > bypassPeak)
                {
                    bypassPeak = abs;
                }

                if (abs > 1.0f)
                {
                    bypassClips++;
                }
            }

            if (bypassClips > 0)
            {
                Interlocked.Add(ref _clipCount, bypassClips);
            }

            RecordPeakLevel(bypassPeak);
            RecordLimiterGainReduction(0.0f);
            return samplesRead;
        }

        float maxPeak = 0.0f;
        float minGrDb = 0.0f;
        long blockClips = 0;
        for (int n = 0; n + _channels <= samplesRead; n += _channels)
        {
            int frameOffset = offset + n;
            for (int ch = 0; ch < _channels; ch++)
            {
                float sample = buffer[frameOffset + ch];
                if (hasPreamp)
                {
                    sample *= preampLinear;
                }

                if (activeCount > 0)
                {
                    BiQuadFilter[] channelFilters = _filters[ch];
                    for (int a = 0; a < activeCount; a++)
                    {
                        sample = channelFilters[_activeBands[a]].Transform(sample);
                    }
                }

                if (limiterEnabled)
                {
                    float preAbs = MathF.Abs(sample);
                    if (preAbs > LIMITER_THRESHOLD)
                    {
                        sample = ApplySoftLimiter(sample);
                        float postAbs = MathF.Abs(sample);
                        if (postAbs > 0.0f)
                        {
                            float grDb = 20.0f * MathF.Log10(postAbs / preAbs);
                            if (float.IsFinite(grDb) && grDb < minGrDb)
                            {
                                minGrDb = grDb;
                            }
                        }
                    }
                }

                buffer[frameOffset + ch] = sample;

                float abs = MathF.Abs(sample);
                if (abs > maxPeak)
                {
                    maxPeak = abs;
                }

                if (abs > 1.0f)
                {
                    blockClips++;
                }
            }
        }

        if (blockClips > 0)
        {
            Interlocked.Add(ref _clipCount, blockClips);
        }

        RecordPeakLevel(maxPeak);
        RecordLimiterGainReduction(minGrDb);
        return samplesRead;
    }
}
