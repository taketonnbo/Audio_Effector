using System;
using System.IO;
using System.Runtime.InteropServices;
using NAudio.Wave;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// Win32 <c>WAVEFORMATEXTENSIBLE</c>（<c>KSDATAFORMAT_SUBTYPE_PCM</c>）を表す <see cref="WaveFormat"/> 実装。
/// NAudio 標準の <see cref="WaveFormatExtensible"/> は 32-bit 指定時に IEEE Float サブフォーマットへ固定されるため、
/// 32-bit 整数 PCM および 24-bit in 32-bit コンテナ整数 PCM を WASAPI 排他モードへ正確に渡す目的で使用します
/// </summary>
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 2)]
internal sealed class PcmWaveFormatExtensible : WaveFormat
{
    /// <summary>
    /// <c>KSDATAFORMAT_SUBTYPE_PCM</c> GUID
    /// </summary>
    public static readonly Guid PcmSubFormat = new("00000001-0000-0010-8000-00aa00389b71");

    private const short ExtensibleExtraSize = 22;

    private readonly short _validBitsPerSample;
    private readonly int _channelMask;
    private readonly Guid _subFormat;

    /// <summary>
    /// 指定されたサンプルレート・コンテナビット深度・有効ビット深度・チャネル数で
    /// <see cref="PcmWaveFormatExtensible"/> を初期化します
    /// </summary>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <param name="containerBitsPerSample">コンテナビット深度（16 / 24 / 32）</param>
    /// <param name="validBitsPerSample">有効ビット深度（1 以上かつコンテナビット深度以下）</param>
    /// <param name="channels">チャネル数（1 以上）</param>
    /// <exception cref="ArgumentOutOfRangeException">いずれかのパラメータが許容範囲外の場合</exception>
    public PcmWaveFormatExtensible(int sampleRate, int containerBitsPerSample, int validBitsPerSample, int channels)
        : base(sampleRate, containerBitsPerSample, channels)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate), "サンプリングレートは正の整数を指定してください。");
        }

        if (channels <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(channels), "チャネル数は正の整数を指定してください。");
        }

        if (containerBitsPerSample is not (16 or 24 or 32))
        {
            throw new ArgumentOutOfRangeException(nameof(containerBitsPerSample), "コンテナビット深度は 16, 24, 32 のいずれかを指定してください。");
        }

        if (validBitsPerSample <= 0 || validBitsPerSample > containerBitsPerSample)
        {
            throw new ArgumentOutOfRangeException(nameof(validBitsPerSample), "有効ビット深度は 1 以上かつコンテナビット深度以下を指定してください。");
        }

        waveFormatTag = WaveFormatEncoding.Extensible;
        extraSize = ExtensibleExtraSize;
        _validBitsPerSample = (short)validBitsPerSample;
        _channelMask = ResolveChannelMask(channels);
        _subFormat = PcmSubFormat;
    }

    /// <summary>
    /// 有効ビット深度（<c>wValidBitsPerSample</c>）を取得します
    /// </summary>
    public int ValidBitsPerSample => _validBitsPerSample;

    /// <summary>
    /// スピーカー配置ビットマスク（<c>dwChannelMask</c>）を取得します
    /// </summary>
    public int ChannelMask => _channelMask;

    /// <summary>
    /// 拡張サブフォーマット GUID（<c>SubFormat</c>）を取得します
    /// </summary>
    public Guid SubFormat => _subFormat;

    /// <inheritdoc />
    public override void Serialize(BinaryWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        base.Serialize(writer);
        writer.Write(_validBitsPerSample);
        writer.Write(_channelMask);
        writer.Write(_subFormat.ToByteArray());
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
    {
        return obj is PcmWaveFormatExtensible other
            && base.Equals(other)
            && _validBitsPerSample == other._validBitsPerSample
            && _channelMask == other._channelMask
            && _subFormat == other._subFormat;
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return HashCode.Combine(base.GetHashCode(), _validBitsPerSample, _channelMask, _subFormat);
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return $"WAVEFORMATEXTENSIBLE PCM {sampleRate}Hz {bitsPerSample}-bit (valid {_validBitsPerSample}-bit) {channels}ch";
    }

    private static int ResolveChannelMask(int channels)
    {
        return channels >= 31 ? int.MaxValue : (1 << channels) - 1;
    }
}
