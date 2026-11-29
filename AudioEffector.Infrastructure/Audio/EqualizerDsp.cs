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

    /// <summary>
    /// 出力音声フォーマット
    /// </summary>
    public WaveFormat WaveFormat => _source.WaveFormat;

    /// <summary>
    /// 現在の適用済みフィルタ状態が全バンド0dB（バイパス状態）かどうか
    /// </summary>
    public bool IsBypassed => Volatile.Read(ref _activeBandCount) == 0;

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
    /// サンプルデータを読み込み、有効なイコライザーフィルターのみを適用します（全バンド0dB時はバイパス）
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

        int activeCount = _activeBandCount;
        if (activeCount == 0 || _channels <= 0)
        {
            return samplesRead;
        }

        for (int n = 0; n + _channels <= samplesRead; n += _channels)
        {
            int frameOffset = offset + n;
            for (int ch = 0; ch < _channels; ch++)
            {
                BiQuadFilter[] channelFilters = _filters[ch];
                float sample = buffer[frameOffset + ch];
                for (int a = 0; a < activeCount; a++)
                {
                    sample = channelFilters[_activeBands[a]].Transform(sample);
                }

                buffer[frameOffset + ch] = sample;
            }
        }

        return samplesRead;
    }
}
