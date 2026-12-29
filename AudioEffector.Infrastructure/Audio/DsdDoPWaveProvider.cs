using System;
using System.IO;
using NAudio.Wave;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// <see cref="DsdDoPWaveProvider"/> が DoP v1.1 パケットを格納する PCM コンテナフォーマット種別
/// </summary>
public enum DoPContainerFormat
{
    /// <summary>
    /// 24-bit パック整数 PCM（3 バイト/サンプル、リトルエンディアン、標準 <c>WAVE_FORMAT_PCM</c>）
    /// </summary>
    Pcm24Packed,

    /// <summary>
    /// 24-bit パック整数 PCM（3 バイト/サンプル、リトルエンディアン、<c>WAVEFORMATEXTENSIBLE</c>）
    /// </summary>
    Pcm24PackedExtensible,

    /// <summary>
    /// 24-bit in 32-bit コンテナ整数 PCM（4 バイト/サンプル、上位 24-bit 有効・下位 8-bit ゼロ埋め、<c>WAVEFORMATEXTENSIBLE</c>）
    /// </summary>
    Pcm24In32Extensible,

    /// <summary>
    /// 32-bit コンテナ整数 PCM（4 バイト/サンプル、上位 24-bit に DoP パケット・下位 8-bit ゼロ埋め、<c>WAVEFORMATEXTENSIBLE</c>）
    /// </summary>
    Pcm32Extensible,

    /// <summary>
    /// 32-bit コンテナ整数 PCM（4 バイト/サンプル、上位 24-bit に DoP パケット・下位 8-bit ゼロ埋め、標準 <c>WAVE_FORMAT_PCM</c>）
    /// </summary>
    Pcm32
}

/// <summary>
/// 非圧縮 DSD 音源（.dsf / .dff）を DoP (DSD over PCM v1.1) の 24-bit パックまたは 32-bit コンテナ PCM フレームへパッキングして出力する <see cref="WaveStream"/>
/// </summary>
public sealed class DsdDoPWaveProvider : WaveStream
{
    private const byte DoPMarkerFirst = 0x05;
    private const byte DoPMarkerSecond = 0xFA;
    private const byte DsdSilenceByte = 0x69;
    private const int BytesPerDoPSample24Bit = 3; // 24bit PCM (LSB: dsdLow, Mid: dsdHigh, MSB: marker)
    private const int BytesPerDoPSample32Bit = 4; // 32bit container PCM (LSB: 0x00, Mid1: dsdLow, Mid2: dsdHigh, MSB: marker)
    private const int DsdBytesPerDoPFramePerChannel = 2; // 16 DSD bits per DoP PCM frame
    private const int DffReadFramesChunk = 1024;

    private static readonly byte[] BitReverseLut = BuildBitReverseLut();

    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private readonly DsdFileHeader _header;
    private readonly int _dopPcmSampleRate;
    private readonly int _channels;
    private readonly long _totalDoPFrames;
    private readonly long _totalDsdBytesPerChannel;
    private readonly byte[] _ioBuffer;
    private readonly byte[][] _channelByteBuffer;
    private readonly object _lock = new();

    private DoPContainerFormat _containerFormat;
    private WaveFormat _waveFormat;
    private int _bytesPerSample;
    private long _lengthBytes;
    private int _channelByteBufferOffset;
    private int _channelByteBufferAvailable;
    private long _currentDsdBytePerChannel;
    private long _currentDoPFrame;
    private bool _useSecondMarker;
    private bool _endOfStreamNotified;
    private bool _disposed;

    /// <summary>
    /// DoP ストリームが末尾（EOF）に到達した際に発生するイベント
    /// </summary>
    public event Action? EndOfStream;

    /// <summary>
    /// 指定された DSD ファイルパスから DoP ストリームプロバイダーを初期化します（既定: 24-bit パック PCM）
    /// </summary>
    /// <param name="filePath">DSD ファイルパス（.dsf / .dff）</param>
    public DsdDoPWaveProvider(string filePath)
        : this(filePath, DoPContainerFormat.Pcm24Packed)
    {
    }

    /// <summary>
    /// 指定された DSD ファイルパスとコンテナフォーマットから DoP ストリームプロバイダーを初期化します
    /// </summary>
    /// <param name="filePath">DSD ファイルパス（.dsf / .dff）</param>
    /// <param name="containerFormat">DoP パケットを格納する PCM コンテナフォーマット種別</param>
    public DsdDoPWaveProvider(string filePath, DoPContainerFormat containerFormat)
        : this(OpenFileStream(filePath), leaveOpen: false, containerFormat: containerFormat)
    {
    }

    /// <summary>
    /// シーク可能な DSD ストリームから DoP ストリームプロバイダーを初期化します（既定: 24-bit パック PCM）
    /// </summary>
    /// <param name="stream">DSD ストリーム</param>
    /// <param name="leaveOpen">破棄時に元ストリームを閉じない場合は true</param>
    public DsdDoPWaveProvider(Stream stream, bool leaveOpen = false)
        : this(stream, leaveOpen, DoPContainerFormat.Pcm24Packed)
    {
    }

    /// <summary>
    /// シーク可能な DSD ストリームとコンテナフォーマットから DoP ストリームプロバイダーを初期化します
    /// </summary>
    /// <param name="stream">DSD ストリーム</param>
    /// <param name="leaveOpen">破棄時に元ストリームを閉じない場合は true</param>
    /// <param name="containerFormat">DoP パケットを格納する PCM コンテナフォーマット種別</param>
    public DsdDoPWaveProvider(Stream stream, bool leaveOpen, DoPContainerFormat containerFormat)
    {
        ArgumentNullException.ThrowIfNull(stream);
        _stream = stream;
        _leaveOpen = leaveOpen;

        try
        {
            _header = DsdFormatParser.ParseHeader(_stream);
            if (_header.IsDstCompressed)
            {
                throw new NotSupportedException("DST 圧縮形式の DSD ファイルは DoP 出力に対応していません。");
            }

            int dopPcmRate = CalculateDoPPcmSampleRate(_header.SampleRate);
            if (dopPcmRate <= 0)
            {
                throw new NotSupportedException($"DoP v1.1 非対応の DSD サンプリングレートです: {_header.SampleRate} Hz");
            }

            _dopPcmSampleRate = dopPcmRate;
            _channels = _header.Channels;
            (_waveFormat, _bytesPerSample) = CreateWaveFormat(_dopPcmSampleRate, _channels, containerFormat);
            _containerFormat = containerFormat;

            long maxBytesPerChannelFromAudio = _header.AudioDataSize / _channels;
            long declaredBytesPerChannel = (_header.SampleCountPerChannel + 7L) / 8L;
            _totalDsdBytesPerChannel = declaredBytesPerChannel > 0
                ? Math.Min(declaredBytesPerChannel, maxBytesPerChannelFromAudio)
                : maxBytesPerChannelFromAudio;

            _totalDoPFrames = _totalDsdBytesPerChannel / DsdBytesPerDoPFramePerChannel;
            _lengthBytes = _totalDoPFrames * _channels * _bytesPerSample;

            int perChannelChunkSize = _header.ContainerType == DsdContainerType.Dsf
                ? _header.BlockSizePerChannel
                : DffReadFramesChunk;
            int channelBufferCapacity = Math.Max(perChannelChunkSize, DsdBytesPerDoPFramePerChannel * 8);

            _channelByteBuffer = new byte[_channels][];
            for (int ch = 0; ch < _channels; ch++)
            {
                _channelByteBuffer[ch] = new byte[channelBufferCapacity];
            }

            _ioBuffer = new byte[perChannelChunkSize * _channels];
            SeekToDsdBytePerChannelLocked(0);
        }
        catch
        {
            if (!_leaveOpen)
            {
                _stream.Dispose();
            }

            throw;
        }
    }

    /// <summary>
    /// DSD サンプリング周波数（Hz）から DoP v1.1 伝送用の 24bit PCM サンプルレート（Hz）を算出します
    /// （DSD64=176,400Hz / DSD128=352,800Hz / DSD256=705,600Hz。非対応時は 0）
    /// </summary>
    /// <param name="dsdSampleRate">DSD の 1-bit サンプリング周波数（Hz）</param>
    /// <returns>DoP 用 24bit PCM サンプルレート（Hz）。非対応の場合は 0</returns>
    public static int CalculateDoPPcmSampleRate(int dsdSampleRate)
    {
        if (dsdSampleRate <= 0 || dsdSampleRate % 16 != 0)
        {
            return 0;
        }

        // 標準 DSD64 (2.8224MHz) / DSD128 (5.6448MHz) / DSD256 (11.2896MHz) および 48kHz 系 (3.072MHz / 6.144MHz / 12.288MHz)
        int pcmRate = dsdSampleRate / 16;
        return pcmRate is 176_400 or 192_000 or 352_800 or 384_000 or 705_600 or 768_000
            ? pcmRate
            : 0;
    }

    /// <summary>
    /// 解析された DSD ヘッダ情報
    /// </summary>
    public DsdFileHeader Header => _header;

    /// <summary>
    /// 現在適用されている DoP コンテナフォーマット種別を取得します
    /// </summary>
    public DoPContainerFormat ContainerFormat
    {
        get
        {
            lock (_lock)
            {
                return _containerFormat;
            }
        }
    }

    /// <summary>
    /// 現在のコンテナ形式における 1 サンプルあたりのバイト幅（3 または 4）を取得します
    /// </summary>
    public int BytesPerSample
    {
        get
        {
            lock (_lock)
            {
                return _bytesPerSample;
            }
        }
    }

    /// <summary>
    /// DoP 出力に使用する PCM コンテナフォーマットを切り替えます（排他フォーマットネゴシエーション用）
    /// </summary>
    /// <param name="containerFormat">切り替え先の PCM コンテナフォーマット種別</param>
    /// <exception cref="ObjectDisposedException">破棄済みのインスタンスに対して呼び出された場合</exception>
    /// <exception cref="ArgumentOutOfRangeException">サポートされていないコンテナフォーマット種別が指定された場合</exception>
    public void SetContainerFormat(DoPContainerFormat containerFormat)
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            (WaveFormat format, int bytesPerSample) = CreateWaveFormat(_dopPcmSampleRate, _channels, containerFormat);
            _containerFormat = containerFormat;
            _waveFormat = format;
            _bytesPerSample = bytesPerSample;
            _lengthBytes = _totalDoPFrames * _channels * _bytesPerSample;
        }
    }

    /// <summary>
    /// 指定された DoP PCM サンプルレート・チャネル数・コンテナ形式に対応する <see cref="NAudio.Wave.WaveFormat"/> とサンプルバイト幅を生成します
    /// </summary>
    /// <param name="dopPcmSampleRate">DoP 用 PCM サンプルレート（Hz）</param>
    /// <param name="channels">チャネル数</param>
    /// <param name="containerFormat">DoP コンテナフォーマット種別</param>
    /// <returns>出力 <see cref="NAudio.Wave.WaveFormat"/> と 1 サンプルあたりのバイト幅（3 または 4）</returns>
    /// <exception cref="ArgumentOutOfRangeException">サポートされていないコンテナフォーマット種別が指定された場合</exception>
    internal static (WaveFormat Format, int BytesPerSample) CreateWaveFormat(
        int dopPcmSampleRate,
        int channels,
        DoPContainerFormat containerFormat)
    {
        return containerFormat switch
        {
            DoPContainerFormat.Pcm24Packed => (
                new WaveFormat(dopPcmSampleRate, bits: 24, channels: channels),
                BytesPerDoPSample24Bit),
            DoPContainerFormat.Pcm24PackedExtensible => (
                new PcmWaveFormatExtensible(dopPcmSampleRate, containerBitsPerSample: 24, validBitsPerSample: 24, channels: channels),
                BytesPerDoPSample24Bit),
            DoPContainerFormat.Pcm24In32Extensible => (
                new PcmWaveFormatExtensible(dopPcmSampleRate, containerBitsPerSample: 32, validBitsPerSample: 24, channels: channels),
                BytesPerDoPSample32Bit),
            DoPContainerFormat.Pcm32Extensible => (
                new PcmWaveFormatExtensible(dopPcmSampleRate, containerBitsPerSample: 32, validBitsPerSample: 32, channels: channels),
                BytesPerDoPSample32Bit),
            DoPContainerFormat.Pcm32 => (
                new WaveFormat(dopPcmSampleRate, bits: 32, channels: channels),
                BytesPerDoPSample32Bit),
            _ => throw new ArgumentOutOfRangeException(nameof(containerFormat), containerFormat, "サポートされていない DoP コンテナフォーマット種別です。")
        };
    }

    /// <inheritdoc />
    public override WaveFormat WaveFormat
    {
        get
        {
            lock (_lock)
            {
                return _waveFormat;
            }
        }
    }

    /// <inheritdoc />
    public override long Length
    {
        get
        {
            lock (_lock)
            {
                return _lengthBytes;
            }
        }
    }

    /// <inheritdoc />
    public override long Position
    {
        get
        {
            lock (_lock)
            {
                return _currentDoPFrame * _channels * _bytesPerSample;
            }
        }
        set
        {
            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                long bytesPerFrame = (long)_channels * _bytesPerSample;
                long clampedBytes = Math.Clamp(value, 0, _lengthBytes);
                long targetFrame = bytesPerFrame > 0 ? clampedBytes / bytesPerFrame : 0;
                targetFrame = Math.Clamp(targetFrame, 0, _totalDoPFrames);
                SeekToDsdBytePerChannelLocked(targetFrame * DsdBytesPerDoPFramePerChannel);
                _currentDoPFrame = targetFrame;
                _useSecondMarker = (targetFrame & 1L) != 0;
                _endOfStreamNotified = false;
            }
        }
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (offset < 0 || count < 0 || offset > buffer.Length - count)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        bool shouldRaiseEndOfStream = false;
        int bytesWritten;

        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            int bytesPerSample = _bytesPerSample;
            int bytesPerFrame = _channels * bytesPerSample;
            int requestedFrames = count / bytesPerFrame;
            if (requestedFrames <= 0 || _currentDoPFrame >= _totalDoPFrames)
            {
                if (_currentDoPFrame >= _totalDoPFrames && !_endOfStreamNotified)
                {
                    _endOfStreamNotified = true;
                    shouldRaiseEndOfStream = true;
                }

                bytesWritten = 0;
            }
            else
            {
                long remainingFrames = _totalDoPFrames - _currentDoPFrame;
                int framesToProduce = (int)Math.Min(requestedFrames, remainingFrames);
                int writePos = offset;
                int framesProduced = 0;
                bool is32BitContainer = bytesPerSample == BytesPerDoPSample32Bit;

                while (framesProduced < framesToProduce)
                {
                    if (!EnsureChannelBytesAvailableLocked(DsdBytesPerDoPFramePerChannel))
                    {
                        break;
                    }

                    byte marker = _useSecondMarker ? DoPMarkerSecond : DoPMarkerFirst;
                    for (int ch = 0; ch < _channels; ch++)
                    {
                        byte b0 = _channelByteBuffer[ch][_channelByteBufferOffset];
                        byte b1 = _channelByteBuffer[ch][_channelByteBufferOffset + 1];

                        // DoP v1.1 は MSB-first 伝送のため、DSF (LSB-first) は各バイトをビット反転する
                        if (_header.IsLsbFirst)
                        {
                            b0 = BitReverseLut[b0];
                            b1 = BitReverseLut[b1];
                        }

                        if (is32BitContainer)
                        {
                            // 32-bit コンテナ Little-Endian (DoP v1.1 MSB-aligned 24-bit in 32-bit slot):
                            // [0]=0x00(パディング), [1]=後半8bit(b1), [2]=前半8bit(b0), [3]=DoPマーカー(0x05/0xFA)
                            buffer[writePos++] = 0x00;
                            buffer[writePos++] = b1;
                            buffer[writePos++] = b0;
                            buffer[writePos++] = marker;
                        }
                        else
                        {
                            // 24-bit パック Little-Endian: [0]=後半8bit(b1), [1]=前半8bit(b0), [2]=DoPマーカー(0x05/0xFA)
                            buffer[writePos++] = b1;
                            buffer[writePos++] = b0;
                            buffer[writePos++] = marker;
                        }
                    }

                    _useSecondMarker = !_useSecondMarker;
                    _channelByteBufferOffset += DsdBytesPerDoPFramePerChannel;
                    _channelByteBufferAvailable -= DsdBytesPerDoPFramePerChannel;
                    _currentDoPFrame++;
                    framesProduced++;
                }

                bytesWritten = framesProduced * bytesPerFrame;
                if (bytesWritten == 0 && !_endOfStreamNotified)
                {
                    _endOfStreamNotified = true;
                    shouldRaiseEndOfStream = true;
                }
            }
        }

        if (shouldRaiseEndOfStream)
        {
            EndOfStream?.Invoke();
        }

        return bytesWritten;
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        lock (_lock)
        {
            if (!_disposed)
            {
                if (disposing && !_leaveOpen)
                {
                    _stream.Dispose();
                }

                _disposed = true;
            }
        }

        base.Dispose(disposing);
    }

    private bool EnsureChannelBytesAvailableLocked(int requiredBytes)
    {
        if (_channelByteBufferAvailable >= requiredBytes)
        {
            return true;
        }

        if (_channelByteBufferAvailable > 0 && _channelByteBufferOffset > 0)
        {
            for (int ch = 0; ch < _channels; ch++)
            {
                Buffer.BlockCopy(
                    _channelByteBuffer[ch],
                    _channelByteBufferOffset,
                    _channelByteBuffer[ch],
                    0,
                    _channelByteBufferAvailable);
            }
        }

        _channelByteBufferOffset = 0;

        while (_channelByteBufferAvailable < requiredBytes)
        {
            int filled = FillNextChunkIntoChannelBuffersLocked(_channelByteBufferAvailable);
            if (filled == 0)
            {
                return _channelByteBufferAvailable >= requiredBytes;
            }

            _channelByteBufferAvailable += filled;
        }

        return true;
    }

    private int FillNextChunkIntoChannelBuffersLocked(int destOffset)
    {
        long remainingPerChannel = _totalDsdBytesPerChannel - _currentDsdBytePerChannel;
        if (remainingPerChannel <= 0)
        {
            return 0;
        }

        int freeCapacity = _channelByteBuffer[0].Length - destOffset;
        if (freeCapacity <= 0)
        {
            return 0;
        }

        if (_header.ContainerType == DsdContainerType.Dsf)
        {
            int blockSize = _header.BlockSizePerChannel;
            int offsetInBlock = (int)(_currentDsdBytePerChannel % blockSize);
            int bytesInCurrentBlock = blockSize - offsetInBlock;
            int toTake = (int)Math.Min(Math.Min(bytesInCurrentBlock, remainingPerChannel), freeCapacity);

            long blockIndex = _currentDsdBytePerChannel / blockSize;
            long blockFileOffset = _header.AudioDataOffset + blockIndex * (long)blockSize * _channels;
            int bytesToReadBlock = blockSize * _channels;

            _stream.Position = blockFileOffset;
            int read = ReadExact(_stream, _ioBuffer.AsSpan(0, bytesToReadBlock));
            if (read <= 0)
            {
                return 0;
            }

            for (int ch = 0; ch < _channels; ch++)
            {
                int chBlockStart = ch * blockSize + offsetInBlock;
                int availableForCh = Math.Clamp(read - chBlockStart, 0, toTake);
                if (availableForCh > 0)
                {
                    Buffer.BlockCopy(_ioBuffer, chBlockStart, _channelByteBuffer[ch], destOffset, availableForCh);
                }

                if (availableForCh < toTake)
                {
                    Array.Fill(_channelByteBuffer[ch], DsdSilenceByte, destOffset + availableForCh, toTake - availableForCh);
                }
            }

            _currentDsdBytePerChannel += toTake;
            return toTake;
        }
        else
        {
            int framesToRead = (int)Math.Min(Math.Min(DffReadFramesChunk, remainingPerChannel), freeCapacity);
            int bytesToRead = framesToRead * _channels;
            long fileOffset = _header.AudioDataOffset + _currentDsdBytePerChannel * _channels;
            _stream.Position = fileOffset;

            int read = ReadExact(_stream, _ioBuffer.AsSpan(0, bytesToRead));
            int framesRead = read / _channels;
            if (framesRead <= 0)
            {
                return 0;
            }

            for (int f = 0; f < framesRead; f++)
            {
                int baseIdx = f * _channels;
                for (int ch = 0; ch < _channels; ch++)
                {
                    _channelByteBuffer[ch][destOffset + f] = _ioBuffer[baseIdx + ch];
                }
            }

            _currentDsdBytePerChannel += framesRead;
            return framesRead;
        }
    }

    private void SeekToDsdBytePerChannelLocked(long targetDsdBytePerChannel)
    {
        _currentDsdBytePerChannel = Math.Clamp(targetDsdBytePerChannel, 0, _totalDsdBytesPerChannel);
        _channelByteBufferOffset = 0;
        _channelByteBufferAvailable = 0;
    }

    private static FileStream OpenFileStream(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("ファイルパスが指定されていません。", nameof(filePath));
        }

        return new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    private static byte[] BuildBitReverseLut()
    {
        byte[] lut = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            byte v = (byte)i;
            byte rev = 0;
            for (int bit = 0; bit < 8; bit++)
            {
                rev = (byte)((rev << 1) | ((v >> bit) & 1));
            }

            lut[i] = rev;
        }

        return lut;
    }

    private static int ReadExact(Stream stream, Span<byte> buffer)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = stream.Read(buffer.Slice(totalRead));
            if (read == 0)
            {
                break;
            }

            totalRead += read;
        }

        return totalRead;
    }
}
