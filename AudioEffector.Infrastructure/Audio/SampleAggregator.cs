using System;
using System.Numerics;
using System.Threading;
using AudioEffector.Application.Common;
using NAudio.Dsp;
using NAudio.Wave;
using Complex = NAudio.Dsp.Complex;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// 音声サンプルをロックフリー循環バッファへ収集し、オンデマンドまたはイベント購読時にFFT（高速フーリエ変換）を実行するDSPクラス。
/// イベント未購読時のオーディオスレッド（<see cref="Read"/>）は事前確保リングバッファへのコピーのみを行い、ヒープ確保・FFT演算を一切実行しません。
/// </summary>
public class SampleAggregator : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly int _fftLength;
    private readonly int _log2FftLength;
    private readonly int _ringLength;
    private readonly int _ringMask;
    private readonly float[] _windowLut;

    // オーディオスレッド書き込み用ステレオリングバッファ（SPSC）
    private readonly float[] _ringBufferL;
    private readonly float[] _ringBufferR;

    // プル型（オンデマンド）読み取り側専用ワークバッファ
    private readonly float[] _pullSampleBuffer;
    private readonly float[] _pullSampleBufferR;
    private readonly Complex[] _pullFftBuffer;

    // レガシーイベント購読時のみ使用するオーディオスレッド側ワークバッファ
    private readonly Complex[] _eventFftBuffer;
    private readonly FftComplex[] _complexResultBuffer;
    private readonly float[] _eventSampleBuffer;

    private int _writeIndex;
    private int _publishedWriteIndex;
    private long _localTotalWrittenSamples;
    private long _totalWrittenSamples;
    private int _pullInProgress;
    private int _eventSampleBufferIndex;

    /// <summary>
    /// FFT計算完了時に発生するイベント（振幅データ）
    /// </summary>
    public event EventHandler<FftCalculatedEventArgs>? FftCalculated;

    /// <summary>
    /// FFT計算完了時に発生するイベント（複素数データ・旧互換）
    /// </summary>
    public event EventHandler<FftEventArgs>? ComplexFftCalculated;

    /// <summary>
    /// FFT窓長（サンプル数）
    /// </summary>
    public int FftLength => _fftLength;

    /// <summary>
    /// 出力音声フォーマット
    /// </summary>
    public WaveFormat WaveFormat => _source.WaveFormat;

    /// <summary>
    /// SampleAggregatorを初期化します
    /// </summary>
    /// <param name="source">入力オーディオソース</param>
    /// <param name="fftLength">FFT長（2以上の2のべき乗、デフォルト: 1024）</param>
    public SampleAggregator(ISampleProvider source, int fftLength = 1024)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (fftLength < 2 || !BitOperations.IsPow2(fftLength))
        {
            throw new ArgumentOutOfRangeException(nameof(fftLength), fftLength, "FFT長は2以上の2のべき乗である必要があります。");
        }

        _source = source;
        _fftLength = fftLength;
        _log2FftLength = BitOperations.Log2((uint)fftLength);
        _ringLength = fftLength * 2;
        _ringMask = _ringLength - 1;

        _windowLut = new float[fftLength];
        for (int i = 0; i < fftLength; i++)
        {
            _windowLut[i] = (float)FastFourierTransform.HammingWindow(i, fftLength);
        }

        _ringBufferL = new float[_ringLength];
        _ringBufferR = new float[_ringLength];
        _pullSampleBuffer = new float[fftLength];
        _pullSampleBufferR = new float[fftLength];
        _pullFftBuffer = new Complex[fftLength];

        _eventFftBuffer = new Complex[fftLength];
        _complexResultBuffer = new FftComplex[fftLength];
        _eventSampleBuffer = new float[fftLength];
        _eventSampleBufferIndex = 0;
    }

    /// <summary>
    /// 音声サンプルを読み込み、ロックフリー循環バッファへ最新波形を記録します。
    /// イベント購読者がいない場合、オーディオスレッド上ではFFT計算・ヒープ確保を一切実行しません。
    /// </summary>
    /// <param name="buffer">出力バッファ</param>
    /// <param name="offset">オフセット</param>
    /// <param name="count">サンプル数</param>
    /// <returns>読み込まれたサンプル数</returns>
    public int Read(float[] buffer, int offset, int count)
    {
        int samplesRead = _source.Read(buffer, offset, count);
        if (samplesRead <= 0)
        {
            return samplesRead;
        }

        int channels = _source.WaveFormat.Channels;
        if (channels <= 0)
        {
            return samplesRead;
        }

        int frameCount = samplesRead / channels;
        if (frameCount <= 0)
        {
            return samplesRead;
        }

        // 1回のReadでリング長を超える場合（例: 192kHz再生）は最新末尾スライスのみをリングへ書き込む
        int startFrame = frameCount > _ringLength ? frameCount - _ringLength : 0;
        int writeIdx = _writeIndex;
        if (channels == 1)
        {
            for (int frame = startFrame; frame < frameCount; frame++)
            {
                float sample = buffer[offset + frame];
                _ringBufferL[writeIdx] = sample;
                _ringBufferR[writeIdx] = sample;
                writeIdx = (writeIdx + 1) & _ringMask;
            }
        }
        else
        {
            for (int frame = startFrame; frame < frameCount; frame++)
            {
                int frameOffset = offset + (frame * channels);
                _ringBufferL[writeIdx] = buffer[frameOffset];
                _ringBufferR[writeIdx] = buffer[frameOffset + 1];
                writeIdx = (writeIdx + 1) & _ringMask;
            }
        }

        _writeIndex = writeIdx;
        _localTotalWrittenSamples += frameCount;
        Volatile.Write(ref _publishedWriteIndex, writeIdx);
        Volatile.Write(ref _totalWrittenSamples, _localTotalWrittenSamples);

        // イベント購読者が存在する場合のみ、後方互換のために同期イベント経路を実行する
        var magHandler = FftCalculated;
        var complexHandler = ComplexFftCalculated;
        if (magHandler is not null || complexHandler is not null)
        {
            for (int n = 0; n < samplesRead; n += channels)
            {
                AddSampleForEvents(buffer[offset + n], magHandler, complexHandler);
            }
        }

        return samplesRead;
    }

    /// <summary>
    /// 循環バッファから直近の <see cref="FftLength"/> サンプルをロックフリーかつゼロアロケーションでコピーします
    /// </summary>
    /// <param name="destination">コピー先バッファ（長さは <see cref="FftLength"/> 以上）</param>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <returns>十分なサンプルが蓄積されておりコピーに成功した場合は <see langword="true"/></returns>
    public bool TryCopyLatestSamples(Span<float> destination, out int sampleRate)
    {
        if (destination.Length < _fftLength || Volatile.Read(ref _totalWrittenSamples) < _fftLength)
        {
            sampleRate = 0;
            return false;
        }

        sampleRate = _source.WaveFormat.SampleRate;

        int writeIdx = Volatile.Read(ref _publishedWriteIndex);
        int startIdx = (writeIdx - _fftLength) & _ringMask;
        int firstPart = Math.Min(_fftLength, _ringLength - startIdx);

        _ringBufferL.AsSpan(startIdx, firstPart).CopyTo(destination);
        int remaining = _fftLength - firstPart;
        if (remaining > 0)
        {
            _ringBufferL.AsSpan(0, remaining).CopyTo(destination.Slice(firstPart, remaining));
        }

        return true;
    }

    /// <summary>
    /// 循環バッファから直近の <see cref="FftLength"/> フレーム分のL/Rステレオ波形をロックフリーかつゼロアロケーションでコピーします
    /// </summary>
    /// <param name="leftDest">左チャネルのコピー先バッファ（長さは <see cref="FftLength"/> 以上）</param>
    /// <param name="rightDest">右チャネルのコピー先バッファ（長さは <see cref="FftLength"/> 以上）</param>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <returns>十分なサンプルが蓄積されておりコピーに成功した場合は <see langword="true"/></returns>
    public bool TryCopyLatestStereoSamples(Span<float> leftDest, Span<float> rightDest, out int sampleRate)
    {
        if (leftDest.Length < _fftLength
            || rightDest.Length < _fftLength
            || Volatile.Read(ref _totalWrittenSamples) < _fftLength)
        {
            sampleRate = 0;
            return false;
        }

        sampleRate = _source.WaveFormat.SampleRate;

        int writeIdx = Volatile.Read(ref _publishedWriteIndex);
        int startIdx = (writeIdx - _fftLength) & _ringMask;
        int firstPart = Math.Min(_fftLength, _ringLength - startIdx);

        _ringBufferL.AsSpan(startIdx, firstPart).CopyTo(leftDest);
        _ringBufferR.AsSpan(startIdx, firstPart).CopyTo(rightDest);
        int remaining = _fftLength - firstPart;
        if (remaining > 0)
        {
            _ringBufferL.AsSpan(0, remaining).CopyTo(leftDest.Slice(firstPart, remaining));
            _ringBufferR.AsSpan(0, remaining).CopyTo(rightDest.Slice(firstPart, remaining));
        }

        return true;
    }

    /// <summary>
    /// 最新の波形スナップショットに対して呼び出し側スレッドでFFTを実行し、ナイキスト周波数までの振幅を書き込みます（ゼロアロケーション）
    /// </summary>
    /// <param name="destination">振幅の書き込み先バッファ（長さは <see cref="FftLength"/> / 2 以上）</param>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <returns>振幅の算出に成功した場合は <see langword="true"/></returns>
    public bool TryCalculateFftMagnitudes(Span<double> destination, out int sampleRate)
    {
        int halfLength = _fftLength / 2;
        if (destination.Length < halfLength)
        {
            sampleRate = 0;
            return false;
        }

        if (Interlocked.CompareExchange(ref _pullInProgress, 1, 0) != 0)
        {
            sampleRate = 0;
            return false;
        }

        try
        {
            if (!TryCopyLatestSamples(_pullSampleBuffer, out sampleRate))
            {
                return false;
            }

            for (int i = 0; i < _fftLength; i++)
            {
                _pullFftBuffer[i].X = _pullSampleBuffer[i] * _windowLut[i];
                _pullFftBuffer[i].Y = 0f;
            }

            FastFourierTransform.FFT(true, _log2FftLength, _pullFftBuffer);

            for (int i = 0; i < halfLength; i++)
            {
                double real = _pullFftBuffer[i].X;
                double imag = _pullFftBuffer[i].Y;
                destination[i] = Math.Sqrt((real * real) + (imag * imag));
            }

            return true;
        }
        finally
        {
            Volatile.Write(ref _pullInProgress, 0);
        }
    }

    /// <summary>
    /// 最新のL/Rステレオ波形スナップショットに対して呼び出し側スレッドでMid/SideそれぞれのFFTを実行し、ナイキスト周波数までの振幅を書き込みます（ゼロアロケーション）
    /// </summary>
    /// <param name="midMagnitudes">Mid成分（(L+R)/2）の振幅書き込み先バッファ（長さは <see cref="FftLength"/> / 2 以上）</param>
    /// <param name="sideMagnitudes">Side成分（(L-R)/2）の振幅書き込み先バッファ（長さは <see cref="FftLength"/> / 2 以上）</param>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <returns>振幅の算出に成功した場合は <see langword="true"/></returns>
    public bool TryCalculateMidSideFftMagnitudes(
        Span<double> midMagnitudes,
        Span<double> sideMagnitudes,
        out int sampleRate)
    {
        int halfLength = _fftLength / 2;
        if (midMagnitudes.Length < halfLength || sideMagnitudes.Length < halfLength)
        {
            sampleRate = 0;
            return false;
        }

        if (Interlocked.CompareExchange(ref _pullInProgress, 1, 0) != 0)
        {
            sampleRate = 0;
            return false;
        }

        try
        {
            if (!TryCopyLatestStereoSamples(_pullSampleBuffer, _pullSampleBufferR, out sampleRate))
            {
                return false;
            }

            // Mid = (L + R) * 0.5
            for (int i = 0; i < _fftLength; i++)
            {
                float mid = 0.5f * (_pullSampleBuffer[i] + _pullSampleBufferR[i]);
                _pullFftBuffer[i].X = mid * _windowLut[i];
                _pullFftBuffer[i].Y = 0f;
            }

            FastFourierTransform.FFT(true, _log2FftLength, _pullFftBuffer);

            for (int i = 0; i < halfLength; i++)
            {
                double real = _pullFftBuffer[i].X;
                double imag = _pullFftBuffer[i].Y;
                midMagnitudes[i] = Math.Sqrt((real * real) + (imag * imag));
            }

            // Side = (L - R) * 0.5
            for (int i = 0; i < _fftLength; i++)
            {
                float side = 0.5f * (_pullSampleBuffer[i] - _pullSampleBufferR[i]);
                _pullFftBuffer[i].X = side * _windowLut[i];
                _pullFftBuffer[i].Y = 0f;
            }

            FastFourierTransform.FFT(true, _log2FftLength, _pullFftBuffer);

            for (int i = 0; i < halfLength; i++)
            {
                double real = _pullFftBuffer[i].X;
                double imag = _pullFftBuffer[i].Y;
                sideMagnitudes[i] = Math.Sqrt((real * real) + (imag * imag));
            }

            return true;
        }
        finally
        {
            Volatile.Write(ref _pullInProgress, 0);
        }
    }

    private void AddSampleForEvents(
        float sampleValue,
        EventHandler<FftCalculatedEventArgs>? magHandler,
        EventHandler<FftEventArgs>? complexHandler)
    {
        _eventSampleBuffer[_eventSampleBufferIndex] = sampleValue;
        _eventSampleBufferIndex++;

        if (_eventSampleBufferIndex >= _fftLength)
        {
            _eventSampleBufferIndex = 0;
            CalculateFftForEvents(magHandler, complexHandler);
        }
    }

    private void CalculateFftForEvents(
        EventHandler<FftCalculatedEventArgs>? magHandler,
        EventHandler<FftEventArgs>? complexHandler)
    {
        for (int i = 0; i < _fftLength; i++)
        {
            _eventFftBuffer[i].X = _eventSampleBuffer[i] * _windowLut[i];
            _eventFftBuffer[i].Y = 0f;
        }

        FastFourierTransform.FFT(true, _log2FftLength, _eventFftBuffer);

        if (magHandler is not null)
        {
            int halfLength = _fftLength / 2;
            var magnitudes = new double[halfLength];
            for (int i = 0; i < halfLength; i++)
            {
                double real = _eventFftBuffer[i].X;
                double imag = _eventFftBuffer[i].Y;
                magnitudes[i] = Math.Sqrt((real * real) + (imag * imag));
            }

            magHandler.Invoke(this, new FftCalculatedEventArgs(magnitudes, _source.WaveFormat.SampleRate));
        }

        if (complexHandler is not null)
        {
            for (int i = 0; i < _fftLength; i++)
            {
                _complexResultBuffer[i] = new FftComplex(_eventFftBuffer[i].X, _eventFftBuffer[i].Y);
            }

            complexHandler.Invoke(this, new FftEventArgs(_complexResultBuffer));
        }
    }
}
