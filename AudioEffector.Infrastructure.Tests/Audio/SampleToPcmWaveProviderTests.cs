using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using AudioEffector.Infrastructure.Audio;
using NAudio.Wave;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Audio;

/// <summary>
/// SampleToPcmWaveProvider および PcmWaveFormatExtensible の量子化精度・クリッピング境界・
/// ゼロアロケーション動作・NAudio WaveBuffer 互換性・Win32 マーシャリングレイアウトを検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class SampleToPcmWaveProviderTests
{
    private sealed class ArraySampleProvider : ISampleProvider
    {
        private readonly float[] _samples;
        private int _position;

        public ArraySampleProvider(float[] samples, int sampleRate = 48000, int channels = 2)
        {
            _samples = samples;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
        }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count)
        {
            int available = _samples.Length - _position;
            if (available <= 0)
            {
                return 0;
            }

            int toCopy = Math.Min(available, count);
            for (int i = 0; i < toCopy; i++)
            {
                buffer[offset + i] = _samples[_position + i];
            }

            _position += toCopy;
            return toCopy;
        }
    }

    private sealed class ConstantSampleProvider : ISampleProvider
    {
        private readonly float _value;

        public ConstantSampleProvider(float value, int sampleRate = 48000, int channels = 2)
        {
            _value = value;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
        }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count)
        {
            for (int i = 0; i < count; i++)
            {
                buffer[offset + i] = _value;
            }

            return count;
        }
    }

    /// <summary>
    /// コンストラクタに不正引数を渡した場合に適切な例外がスローされることを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_不正引数指定時_適切な例外をスローすること()
    {
        // Arrange
        var source = new ArraySampleProvider([0.0f, 0.0f]);

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new SampleToPcmWaveProvider(null!, PcmOutputFormat.Pcm32));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SampleToPcmWaveProvider(source, PcmOutputFormat.Pcm32, scratchBufferFrames: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SampleToPcmWaveProvider(source, (PcmOutputFormat)999));
    }

    /// <summary>
    /// PcmWaveFormatExtensible が Win32 WAVEFORMATEXTENSIBLE（40 バイト・KSDATAFORMAT_SUBTYPE_PCM）として正しく構築・マーシャリングされることを検証します。
    /// </summary>
    [Theory]
    [InlineData(44100, 32, 32, 2, 8, 0x3)]
    [InlineData(96000, 32, 24, 2, 8, 0x3)]
    [InlineData(48000, 24, 24, 2, 6, 0x3)]
    [InlineData(44100, 16, 16, 1, 2, 0x1)]
    public void PcmWaveFormatExtensible_各ビット深度構成_Win32構造体レイアウトと属性が一致すること(
        int sampleRate,
        int containerBits,
        int validBits,
        int channels,
        int expectedBlockAlign,
        int expectedChannelMask)
    {
        // Arrange
        var sut = new PcmWaveFormatExtensible(sampleRate, containerBits, validBits, channels);

        // Act
        int structSize = Marshal.SizeOf(sut);
        IntPtr ptr = WaveFormat.MarshalToPtr(sut);
        byte[] raw = new byte[structSize];
        try
        {
            Marshal.Copy(ptr, raw, 0, structSize);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }

        // Assert
        Assert.Equal(40, structSize);
        Assert.Equal(WaveFormatEncoding.Extensible, sut.Encoding);
        Assert.Equal(sampleRate, sut.SampleRate);
        Assert.Equal(containerBits, sut.BitsPerSample);
        Assert.Equal(validBits, sut.ValidBitsPerSample);
        Assert.Equal(channels, sut.Channels);
        Assert.Equal(expectedBlockAlign, sut.BlockAlign);
        Assert.Equal(22, sut.ExtraSize);
        Assert.Equal(expectedChannelMask, sut.ChannelMask);
        Assert.Equal(PcmWaveFormatExtensible.PcmSubFormat, sut.SubFormat);

        // Win32 WAVEFORMATEXTENSIBLE バイナリレイアウト検証
        Assert.Equal((ushort)WaveFormatEncoding.Extensible, BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(0, 2)));
        Assert.Equal((ushort)channels, BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(2, 2)));
        Assert.Equal(sampleRate, BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(4, 4)));
        Assert.Equal(expectedBlockAlign, BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(12, 2)));
        Assert.Equal(containerBits, BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(14, 2)));
        Assert.Equal(22, BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(16, 2)));
        Assert.Equal(validBits, BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(18, 2)));
        Assert.Equal(expectedChannelMask, BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(20, 4)));
        Assert.Equal(PcmWaveFormatExtensible.PcmSubFormat, new Guid(raw.AsSpan(24, 16)));
    }

    /// <summary>
    /// 32-bit 有効と 24-bit in 32-bit コンテナの PcmWaveFormatExtensible が Equals/GetHashCode で正しく区別されることを検証します。
    /// </summary>
    [Fact]
    public void PcmWaveFormatExtensible_有効ビット深度が異なる場合_非等価と判定されること()
    {
        // Arrange
        var pcm32 = new PcmWaveFormatExtensible(48000, 32, 32, 2);
        var pcm32Same = new PcmWaveFormatExtensible(48000, 32, 32, 2);
        var pcm24In32 = new PcmWaveFormatExtensible(48000, 32, 24, 2);

        // Act & Assert
        Assert.Equal(pcm32, pcm32Same);
        Assert.Equal(pcm32.GetHashCode(), pcm32Same.GetHashCode());
        Assert.NotEqual(pcm32, pcm24In32);
    }

    /// <summary>
    /// 16-bit 整数 PCM 変換で境界値・範囲外クランプ・NaN 無音化・Bit-Exact 復元が正しく行われることを検証します。
    /// </summary>
    [Fact]
    public void Read_Pcm16境界値および非有限値入力時_期待される16bit整数PCMバイト列を出力すること()
    {
        // Arrange
        float[] input =
        [
            -1.0f,
            1.0f,
            0.0f,
            0.5f,
            -0.5f,
            1.5f,
            -2.0f,
            float.NaN,
            float.PositiveInfinity,
            float.NegativeInfinity
        ];
        var sut = new SampleToPcmWaveProvider(new ArraySampleProvider(input, 44100, channels: 2), PcmOutputFormat.Pcm16);
        byte[] output = new byte[input.Length * 2];

        // Act
        int bytesRead = sut.Read(output, 0, output.Length);

        // Assert
        Assert.Equal(output.Length, bytesRead);
        Assert.Equal(WaveFormatEncoding.Pcm, sut.WaveFormat.Encoding);
        Assert.Equal(16, sut.WaveFormat.BitsPerSample);

        short[] expected = [short.MinValue, short.MaxValue, 0, 16384, -16384, short.MaxValue, short.MinValue, 0, short.MaxValue, short.MinValue];
        for (int i = 0; i < expected.Length; i++)
        {
            short actual = BinaryPrimitives.ReadInt16LittleEndian(output.AsSpan(i * 2, 2));
            Assert.Equal(expected[i], actual);
        }
    }

    /// <summary>
    /// 24-bit パック整数 PCM および 24-bit in 32-bit コンテナ変換で境界値・範囲外クランプ・下位 8-bit ゼロ埋めが正しく行われることを検証します。
    /// </summary>
    [Fact]
    public void Read_Pcm24およびPcm24In32境界値入力時_期待される24bit整数PCMバイト列を出力すること()
    {
        // Arrange
        float[] input = [-1.0f, 1.0f, 0.0f, 0.5f, 1.5f, float.NaN];
        int[] expected24 = [-8388608, 8388607, 0, 4194304, 8388607, 0];

        var sutPacked = new SampleToPcmWaveProvider(new ArraySampleProvider(input, 96000, channels: 2), PcmOutputFormat.Pcm24);
        var sutIn32 = new SampleToPcmWaveProvider(new ArraySampleProvider(input, 96000, channels: 2), PcmOutputFormat.Pcm24In32);

        byte[] packedOut = new byte[input.Length * 3];
        byte[] in32Out = new byte[input.Length * 4];

        // Act
        int packedRead = sutPacked.Read(packedOut, 0, packedOut.Length);
        int in32Read = sutIn32.Read(in32Out, 0, in32Out.Length);

        // Assert
        Assert.Equal(packedOut.Length, packedRead);
        Assert.Equal(in32Out.Length, in32Read);
        Assert.Equal(24, sutPacked.WaveFormat.BitsPerSample);
        Assert.IsType<PcmWaveFormatExtensible>(sutIn32.WaveFormat);
        Assert.Equal(32, sutIn32.WaveFormat.BitsPerSample);
        Assert.Equal(24, ((PcmWaveFormatExtensible)sutIn32.WaveFormat).ValidBitsPerSample);

        for (int i = 0; i < expected24.Length; i++)
        {
            int b0 = packedOut[i * 3];
            int b1 = packedOut[i * 3 + 1];
            int b2 = packedOut[i * 3 + 2];
            int packedVal = (b0 | (b1 << 8) | (b2 << 16));
            if ((packedVal & 0x800000) != 0)
            {
                packedVal |= unchecked((int)0xFF000000);
            }

            Assert.Equal(expected24[i], packedVal);

            // 24-bit in 32-bit: 下位バイトが 0、上位 3 バイトが 24-bit 符号付き整数と一致
            Assert.Equal(0, in32Out[i * 4]);
            int containerVal = BinaryPrimitives.ReadInt32LittleEndian(in32Out.AsSpan(i * 4, 4));
            Assert.Equal(expected24[i] << 8, containerVal);
        }
    }

    /// <summary>
    /// 32-bit 整数 PCM 変換で境界値・範囲外クランプ・24-bit 音源の無劣化ビットシフト整合が保たれることを検証します。
    /// </summary>
    [Fact]
    public void Read_Pcm32境界値および24bit音源値入力時_期待される32bit整数PCMバイト列を出力すること()
    {
        // Arrange
        const int source24Sample = 1234567;
        float[] input = [-1.0f, 1.0f, 0.0f, source24Sample / 8388608.0f, -1.5f, float.NaN];
        var sut = new SampleToPcmWaveProvider(new ArraySampleProvider(input, 192000, channels: 2), PcmOutputFormat.Pcm32, useExtensibleFormat: true);
        byte[] output = new byte[input.Length * 4];

        // Act
        int bytesRead = sut.Read(output, 0, output.Length);

        // Assert
        Assert.Equal(output.Length, bytesRead);
        Assert.IsType<PcmWaveFormatExtensible>(sut.WaveFormat);
        Assert.Equal(32, sut.WaveFormat.BitsPerSample);
        Assert.Equal(32, ((PcmWaveFormatExtensible)sut.WaveFormat).ValidBitsPerSample);

        int[] expected = [int.MinValue, int.MaxValue, 0, source24Sample << 8, int.MinValue, 0];
        for (int i = 0; i < expected.Length; i++)
        {
            int actual = BinaryPrimitives.ReadInt32LittleEndian(output.AsSpan(i * 4, 4));
            Assert.Equal(expected[i], actual);
        }
    }

    /// <summary>
    /// 内部スクラッチバッファを超える大容量要求および非ゼロオフセット・端数バイト指定時でも、フレーム境界を保って全データ変換できることを検証します。
    /// </summary>
    [Fact]
    public void Read_スクラッチ超過サイズと非ゼロオフセットおよび端数バイト指定時_フレーム境界で正確に書き込むこと()
    {
        // Arrange: スクラッチは 4 フレーム、要求は 10 フレーム + 端数 3 バイト
        float[] input = new float[20];
        for (int i = 0; i < input.Length; i++)
        {
            input[i] = (i - 10) / 10.0f;
        }

        var sut = new SampleToPcmWaveProvider(
            new ArraySampleProvider(input, 48000, channels: 2),
            PcmOutputFormat.Pcm16,
            scratchBufferFrames: 4);
        byte[] buffer = new byte[100];
        Array.Fill(buffer, (byte)0xAA);
        const int offset = 7;

        // Act: 10 フレーム = 40 バイト + 端数 3 バイト = 43 バイト要求
        int bytesRead = sut.Read(buffer, offset, 43);

        // Assert: フレーム境界（40 バイト）のみ書き込まれ、前後ガード領域は未変更
        Assert.Equal(40, bytesRead);
        for (int i = 0; i < offset; i++)
        {
            Assert.Equal(0xAA, buffer[i]);
        }

        for (int i = offset + 40; i < buffer.Length; i++)
        {
            Assert.Equal(0xAA, buffer[i]);
        }

        short first = BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(offset, 2));
        short center = BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(offset + 20, 2));
        Assert.Equal(short.MinValue, first);
        Assert.Equal(0, center);
    }

    /// <summary>
    /// Read コールバックがヒープアロケーション 0 バイトで完走し、NAudio WaveBuffer の ByteBuffer でも安全に動作することを検証します。
    /// </summary>
    [Theory]
    [InlineData(PcmOutputFormat.Pcm32)]
    [InlineData(PcmOutputFormat.Pcm24In32)]
    [InlineData(PcmOutputFormat.Pcm24)]
    [InlineData(PcmOutputFormat.Pcm16)]
    public void Read_ウォームアップ後の連続読み取り時_ゼロアロケーションかつWaveBuffer互換で動作すること(PcmOutputFormat format)
    {
        // Arrange
        var source = new ConstantSampleProvider(0.25f, sampleRate: 48000, channels: 2);
        var sut = new SampleToPcmWaveProvider(source, format, useExtensibleFormat: true, scratchBufferFrames: 128);
        int requestBytes = 512 * sut.WaveFormat.BlockAlign; // スクラッチ 128 フレームを超えるチャンク分割読み取り
        var waveBuffer = new WaveBuffer(new byte[requestBytes]);

        // ウォームアップ（JIT 完了）
        int warmupRead = sut.Read(waveBuffer.ByteBuffer, 0, requestBytes);
        Assert.Equal(requestBytes, warmupRead);

        // Act
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        int bytesRead = sut.Read(waveBuffer.ByteBuffer, 0, requestBytes);
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();

        // Assert
        Assert.Equal(requestBytes, bytesRead);
        Assert.Equal(0L, allocAfter - allocBefore);
    }
}
