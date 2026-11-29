using System;
using System.IO;
using NAudio.Wave;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// 非圧縮 DSD 音源（.dsf / .dff）を DoP (DSD over PCM v1.1) 24bit PCM フレームへパッキングして出力する <see cref="WaveStream"/>
/// </summary>
public sealed class DsdDoPWaveProvider : WaveStream
{
    private const byte DoPMarkerFirst = 0x05;
    private const byte DoPMarkerSecond = 0xFA;
    private const byte DsdSilenceByte = 0x69;
    private const int BytesPerDoPSample = 3; // 24bit PCM (LSB: dsdLow, Mid: dsdHigh, MSB: marker)
    private const int DsdBytesPerDoPFramePerChannel = 2; // 16 DSD bits per 24bit PCM frame
    private const int DffReadFramesChunk = 1024;

    private static readonly byte[] BitReverseLut = BuildBitReverseLut();

    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private readonly DsdFileHeader _header;
    private readonly WaveFormat _waveFormat;
    private readonly int _channels;
    private readonly long _totalDoPFrames;
    private readonly long _totalDsdBytesPerChannel;
    private readonly long _lengthBytes;
    private readonly byte[] _ioBuffer;
    private readonly byte[][] _channelByteBuffer;
    private readonly object _lock = new();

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
    /// 指定された DSD ファイルパスから DoP ストリームプロバイダーを初期化します
    /// </summary>
    /// <param name="filePath">DSD ファイルパス（.dsf / .dff）</param>
    public DsdDoPWaveProvider(string filePath)
        : this(OpenFileStream(filePath), leaveOpen: false)
    {
    }

    /// <summary>
    /// シーク可能な DSD ストリームから DoP ストリームプロバイダーを初期化します
    /// </summary>
    /// <param name="stream">DSD ストリーム</param>
    /// <param name="leaveOpen">破棄時に元ストリームを閉じない場合は true</param>
    public DsdDoPWaveProvider(Stream stream, bool leaveOpen = false)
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

            _channels = _header.Channels;
            _waveFormat = new WaveFormat(dopPcmRate, 24, _channels);

            long maxBytesPerChannelFromAudio = _header.AudioDataSize / _channels;
            long declaredBytesPerChannel = (_header.SampleCountPerChannel + 7L) / 8L;
            _totalDsdBytesPerChannel = declaredBytesPerChannel > 0
                ? Math.Min(declaredBytesPerChannel, maxBytesPerChannelFromAudio)
                : maxBytesPerChannelFromAudio;

            _totalDoPFrames = _totalDsdBytesPerChannel / DsdBytesPerDoPFramePerChannel;
            _lengthBytes = _totalDoPFrames * _channels * BytesPerDoPSample;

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

    /// <inheritdoc />
    public override WaveFormat WaveFormat => _waveFormat;

    /// <inheritdoc />
    public override long Length => _lengthBytes;

    /// <inheritdoc />
    public override long Position
    {
        get
        {
            lock (_lock)
            {
                return _currentDoPFrame * _channels * BytesPerDoPSample;
            }
        }
        set
        {
            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                long bytesPerFrame = (long)_channels * BytesPerDoPSample;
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
        if (offset < 0 || count < 0 || offset + count > buffer.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        bool shouldRaiseEndOfStream = false;
        int bytesWritten;

        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            int bytesPerFrame = _channels * BytesPerDoPSample;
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

                        // 24bit Little-Endian PCM 枠: [0]=後半8bit(LSB), [1]=前半8bit(Mid), [2]=DoPマーカー(MSB)
                        buffer[writePos++] = b1;
                        buffer[writePos++] = b0;
                        buffer[writePos++] = marker;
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
