using System;
using NAudio.Wave;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// <see cref="SampleToPcmWaveProvider"/> が出力する整数 PCM フォーマット種別
/// </summary>
public enum PcmOutputFormat
{
    /// <summary>
    /// 32-bit 符号付き整数 PCM（4 バイト/サンプル、リトルエンディアン）
    /// </summary>
    Pcm32,

    /// <summary>
    /// 32-bit コンテナ上位 24-bit 有効符号付き整数 PCM（4 バイト/サンプル、下位 8-bit ゼロ埋め、WAVEFORMATEXTENSIBLE）
    /// </summary>
    Pcm24In32,

    /// <summary>
    /// 24-bit パック符号付き整数 PCM（3 バイト/サンプル、リトルエンディアン）
    /// </summary>
    Pcm24,

    /// <summary>
    /// 16-bit 符号付き整数 PCM（2 バイト/サンプル、リトルエンディアン）
    /// </summary>
    Pcm16
}

/// <summary>
/// 32-bit IEEE Float の <see cref="ISampleProvider"/> を指定された整数 PCM（32-bit / 24-bit in 32-bit / 24-bit / 16-bit）へ
/// リアルタイム変換するゼロアロケーション <see cref="IWaveProvider"/> 実装
/// </summary>
public sealed class SampleToPcmWaveProvider : IWaveProvider
{
    /// <summary>
    /// 既定の内部スクラッチバッファフレーム数
    /// </summary>
    public const int DefaultScratchBufferFrames = 2048;

    private const double Scale16Bit = 32768.0;
    private const double Scale24Bit = 8388608.0;
    private const double Min24Bit = -8388608.0;
    private const double Max24Bit = 8388607.0;
    private const double Scale32Bit = 2147483648.0;

    private readonly ISampleProvider _source;
    private readonly PcmOutputFormat _format;
    private readonly WaveFormat _waveFormat;
    private readonly int _channels;
    private readonly int _bytesPerSample;
    private readonly int _bytesPerFrame;
    private readonly float[] _sampleBuffer;

    /// <summary>
    /// 指定されたソースプロバイダーと出力整数 PCM フォーマットで <see cref="SampleToPcmWaveProvider"/> を初期化します
    /// </summary>
    /// <param name="source">変換元の 32-bit IEEE Float サンプルプロバイダー</param>
    /// <param name="format">変換先の整数 PCM フォーマット種別</param>
    /// <param name="useExtensibleFormat">
    /// <c>WAVEFORMATEXTENSIBLE</c> として公開する場合は <see langword="true"/>（<see cref="PcmOutputFormat.Pcm24In32"/> では常に有効）
    /// </param>
    /// <param name="scratchBufferFrames">事前確保する内部読み取りバッファのフレーム数</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> が <see langword="null"/> の場合</exception>
    /// <exception cref="ArgumentException">ソースのサンプリングレートまたはチャネル数が不正な場合</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="format"/> または <paramref name="scratchBufferFrames"/> が不正な場合</exception>
    public SampleToPcmWaveProvider(
        ISampleProvider source,
        PcmOutputFormat format,
        bool useExtensibleFormat = false,
        int scratchBufferFrames = DefaultScratchBufferFrames)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));

        WaveFormat sourceFormat = source.WaveFormat ?? throw new ArgumentException("ソースの WaveFormat が null です。", nameof(source));
        if (sourceFormat.SampleRate <= 0 || sourceFormat.Channels <= 0)
        {
            throw new ArgumentException("ソースのサンプリングレートおよびチャネル数は正の整数である必要があります。", nameof(source));
        }

        if (scratchBufferFrames <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scratchBufferFrames), "スクラッチバッファフレーム数は正の整数を指定してください。");
        }

        _format = format;
        _channels = sourceFormat.Channels;
        (_waveFormat, _bytesPerSample) = CreateWaveFormat(sourceFormat.SampleRate, _channels, format, useExtensibleFormat);
        _bytesPerFrame = _bytesPerSample * _channels;
        _sampleBuffer = new float[checked(scratchBufferFrames * _channels)];
    }

    /// <inheritdoc />
    public WaveFormat WaveFormat => _waveFormat;

    /// <summary>
    /// 適用されている整数 PCM 出力フォーマット種別を取得します
    /// </summary>
    public PcmOutputFormat OutputFormat => _format;

    /// <inheritdoc />
    public int Read(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (offset < 0 || count < 0 || offset > buffer.Length - count)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "バッファのオフセットまたはサイズが範囲外です。");
        }

        int requestedFrames = count / _bytesPerFrame;
        if (requestedFrames <= 0)
        {
            return 0;
        }

        int maxFramesPerChunk = _sampleBuffer.Length / _channels;
        int remainingFrames = requestedFrames;
        int writeOffset = offset;
        int totalSamplesWritten = 0;

        while (remainingFrames > 0)
        {
            int framesToRead = Math.Min(remainingFrames, maxFramesPerChunk);
            int samplesToRead = framesToRead * _channels;
            int samplesRead = _source.Read(_sampleBuffer, 0, samplesToRead);
            if (samplesRead <= 0)
            {
                break;
            }

            int alignedSamples = samplesRead - (samplesRead % _channels);
            if (alignedSamples > 0)
            {
                WriteSamples(buffer, writeOffset, alignedSamples);
                writeOffset += alignedSamples * _bytesPerSample;
                totalSamplesWritten += alignedSamples;
            }

            int framesRead = alignedSamples / _channels;
            remainingFrames -= framesRead;
            if (samplesRead < samplesToRead)
            {
                break;
            }
        }

        return totalSamplesWritten * _bytesPerSample;
    }

    private static (WaveFormat Format, int BytesPerSample) CreateWaveFormat(
        int sampleRate,
        int channels,
        PcmOutputFormat format,
        bool useExtensibleFormat)
    {
        return format switch
        {
            PcmOutputFormat.Pcm32 => (
                useExtensibleFormat
                    ? new PcmWaveFormatExtensible(sampleRate, containerBitsPerSample: 32, validBitsPerSample: 32, channels: channels)
                    : new WaveFormat(sampleRate, bits: 32, channels: channels),
                4),
            PcmOutputFormat.Pcm24In32 => (
                new PcmWaveFormatExtensible(sampleRate, containerBitsPerSample: 32, validBitsPerSample: 24, channels: channels),
                4),
            PcmOutputFormat.Pcm24 => (
                useExtensibleFormat
                    ? new PcmWaveFormatExtensible(sampleRate, containerBitsPerSample: 24, validBitsPerSample: 24, channels: channels)
                    : new WaveFormat(sampleRate, bits: 24, channels: channels),
                3),
            PcmOutputFormat.Pcm16 => (
                useExtensibleFormat
                    ? new PcmWaveFormatExtensible(sampleRate, containerBitsPerSample: 16, validBitsPerSample: 16, channels: channels)
                    : new WaveFormat(sampleRate, bits: 16, channels: channels),
                2),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "サポートされていない整数 PCM フォーマット種別です。")
        };
    }

    private void WriteSamples(byte[] destination, int destOffset, int sampleCount)
    {
        int writePos = destOffset;
        switch (_format)
        {
            case PcmOutputFormat.Pcm32:
                for (int i = 0; i < sampleCount; i++)
                {
                    int sample32 = QuantizeToInt32(_sampleBuffer[i]);
                    destination[writePos] = (byte)sample32;
                    destination[writePos + 1] = (byte)(sample32 >> 8);
                    destination[writePos + 2] = (byte)(sample32 >> 16);
                    destination[writePos + 3] = (byte)(sample32 >> 24);
                    writePos += 4;
                }
                break;

            case PcmOutputFormat.Pcm24In32:
                for (int i = 0; i < sampleCount; i++)
                {
                    int sample24 = QuantizeToInt24(_sampleBuffer[i]);
                    destination[writePos] = 0;
                    destination[writePos + 1] = (byte)sample24;
                    destination[writePos + 2] = (byte)(sample24 >> 8);
                    destination[writePos + 3] = (byte)(sample24 >> 16);
                    writePos += 4;
                }
                break;

            case PcmOutputFormat.Pcm24:
                for (int i = 0; i < sampleCount; i++)
                {
                    int sample24 = QuantizeToInt24(_sampleBuffer[i]);
                    destination[writePos] = (byte)sample24;
                    destination[writePos + 1] = (byte)(sample24 >> 8);
                    destination[writePos + 2] = (byte)(sample24 >> 16);
                    writePos += 3;
                }
                break;

            case PcmOutputFormat.Pcm16:
                for (int i = 0; i < sampleCount; i++)
                {
                    short sample16 = QuantizeToInt16(_sampleBuffer[i]);
                    destination[writePos] = (byte)sample16;
                    destination[writePos + 1] = (byte)(sample16 >> 8);
                    writePos += 2;
                }
                break;
        }
    }

    private static double NormalizeSample(float sample)
    {
        if (float.IsNaN(sample))
        {
            return 0.0;
        }

        if (sample >= 1.0f)
        {
            return 1.0;
        }

        if (sample <= -1.0f)
        {
            return -1.0;
        }

        return sample;
    }

    private static int QuantizeToInt32(float sample)
    {
        double scaled = Math.Round(NormalizeSample(sample) * Scale32Bit, MidpointRounding.ToEven);
        return (int)Math.Clamp(scaled, int.MinValue, int.MaxValue);
    }

    private static int QuantizeToInt24(float sample)
    {
        double scaled = Math.Round(NormalizeSample(sample) * Scale24Bit, MidpointRounding.ToEven);
        return (int)Math.Clamp(scaled, Min24Bit, Max24Bit);
    }

    private static short QuantizeToInt16(float sample)
    {
        double scaled = Math.Round(NormalizeSample(sample) * Scale16Bit, MidpointRounding.ToEven);
        return (short)Math.Clamp(scaled, short.MinValue, short.MaxValue);
    }
}
