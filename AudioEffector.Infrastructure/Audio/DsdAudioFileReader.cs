using System;
using System.IO;
using System.Runtime.InteropServices;
using NAudio.Wave;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// 非圧縮 DSD 音源（.dsf / .dff）をリアルタイムに 32-bit float PCM へデシメーション変換するオーディオリーダー
/// </summary>
public sealed class DsdAudioFileReader : AudioSampleStream
{
    private const byte DsdSilenceByte = 0x69; // 01101001b (+1/-1 均等・DC オフセット 0)
    private const float SacdGainCorrection = 1.9952623f; // +6.0 dB (0 dB SACD = -6 dBFS PCM 補正)
    private const int DffReadFramesChunk = 1024;

    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private readonly DsdFileHeader _header;
    private readonly WaveFormat _waveFormat;
    private readonly int _channels;
    private readonly int _decimationRatio;
    private readonly int _bytesPerPcmSample;
    private readonly int _windowBytes;
    private readonly long _totalPcmFrames;
    private readonly long _totalDsdBytesPerChannel;
    private readonly long _lengthBytes;
    private readonly float[][] _firLut; // [windowByteIndex][byteValue 0..255]
    private readonly byte[][] _historyBuffers; // [channel][windowBytes]
    private readonly int[] _historyWriteIndex;
    private readonly byte[] _ioBuffer;
    private readonly byte[][] _channelByteBuffer;
    private readonly object _lock = new();
    private float[] _byteReadTempBuffer = Array.Empty<float>();

    private int _channelByteBufferOffset;
    private int _channelByteBufferAvailable;
    private long _currentDsdBytePerChannel;
    private long _currentPcmFrame;
    private bool _disposed;

    /// <summary>
    /// 指定された DSD ファイルパスからリーダーを初期化します
    /// </summary>
    /// <param name="filePath">DSD ファイルパス（.dsf / .dff）</param>
    public DsdAudioFileReader(string filePath)
        : this(OpenFileStream(filePath), leaveOpen: false)
    {
    }

    /// <summary>
    /// シーク可能な DSD ストリームからリーダーを初期化します
    /// </summary>
    /// <param name="stream">DSD ストリーム</param>
    /// <param name="leaveOpen">破棄時に元ストリームを閉じない場合は true</param>
    public DsdAudioFileReader(Stream stream, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        _stream = stream;
        _leaveOpen = leaveOpen;

        try
        {
            _header = DsdFormatParser.ParseHeader(_stream);
            if (_header.IsDstCompressed)
            {
                throw new NotSupportedException("DST 圧縮形式の DSD ファイルは現在サポートされていません。");
            }

            _channels = _header.Channels;
            _decimationRatio = ResolveDecimationRatio(_header.SampleRate);
            _bytesPerPcmSample = _decimationRatio / 8;
            int pcmSampleRate = Math.Max(8000, _header.SampleRate / _decimationRatio);
            _waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(pcmSampleRate, _channels);

            long maxBytesPerChannelFromAudio = _header.AudioDataSize / _channels;
            long declaredBytesPerChannel = (_header.SampleCountPerChannel + 7L) / 8L;
            _totalDsdBytesPerChannel = declaredBytesPerChannel > 0
                ? Math.Min(declaredBytesPerChannel, maxBytesPerChannelFromAudio)
                : maxBytesPerChannelFromAudio;

            _totalPcmFrames = _totalDsdBytesPerChannel / _bytesPerPcmSample;
            _lengthBytes = _totalPcmFrames * _channels * sizeof(float);

            int tapCount = _decimationRatio * 2;
            _windowBytes = tapCount / 8;
            _firLut = BuildFirLookupTable(tapCount, _decimationRatio, _header.IsLsbFirst);

            _historyBuffers = new byte[_channels][];
            _historyWriteIndex = new int[_channels];
            _channelByteBuffer = new byte[_channels][];
            int perChannelChunkSize = _header.ContainerType == DsdContainerType.Dsf
                ? _header.BlockSizePerChannel
                : DffReadFramesChunk;
            int channelBufferCapacity = Math.Max(perChannelChunkSize, _bytesPerPcmSample * 4);

            for (int ch = 0; ch < _channels; ch++)
            {
                _historyBuffers[ch] = new byte[_windowBytes];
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
    /// 解析された DSD ヘッダ情報
    /// </summary>
    public DsdFileHeader Header => _header;

    /// <summary>
    /// 適用されている DSD-to-PCM デシメーション比（例: 32, 64, 128）
    /// </summary>
    public int DecimationRatio => _decimationRatio;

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
                return _currentPcmFrame * _channels * sizeof(float);
            }
        }
        set
        {
            lock (_lock)
            {
                ThrowIfDisposed();
                long bytesPerFrame = (long)_channels * sizeof(float);
                long clampedBytes = Math.Clamp(value, 0, _lengthBytes);
                long targetFrame = bytesPerFrame > 0 ? clampedBytes / bytesPerFrame : 0;
                targetFrame = Math.Clamp(targetFrame, 0, _totalPcmFrames);
                SeekToDsdBytePerChannelLocked(targetFrame * _bytesPerPcmSample);
                _currentPcmFrame = targetFrame;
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

        int floatCount = count / sizeof(float);
        if (floatCount == 0)
        {
            return 0;
        }

        Span<float> floatSpan = MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, floatCount * sizeof(float)));
        lock (_lock)
        {
            if (_byteReadTempBuffer.Length < floatCount)
            {
                _byteReadTempBuffer = new float[floatCount];
            }

            int samplesRead = Read(_byteReadTempBuffer, 0, floatCount);
            _byteReadTempBuffer.AsSpan(0, samplesRead).CopyTo(floatSpan);
            return samplesRead * sizeof(float);
        }
    }

    /// <inheritdoc />
    public override int Read(float[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (offset < 0 || count < 0 || offset + count > buffer.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        lock (_lock)
        {
            ThrowIfDisposed();

            int requestedFrames = count / _channels;
            if (requestedFrames <= 0 || _currentPcmFrame >= _totalPcmFrames)
            {
                return 0;
            }

            long remainingFrames = _totalPcmFrames - _currentPcmFrame;
            int framesToProduce = (int)Math.Min(requestedFrames, remainingFrames);
            int writePos = offset;
            int framesProduced = 0;

            while (framesProduced < framesToProduce)
            {
                if (!EnsureChannelBytesAvailableLocked(_bytesPerPcmSample))
                {
                    break;
                }

                for (int ch = 0; ch < _channels; ch++)
                {
                    byte[] history = _historyBuffers[ch];
                    int histIdx = _historyWriteIndex[ch];
                    byte[] src = _channelByteBuffer[ch];

                    for (int b = 0; b < _bytesPerPcmSample; b++)
                    {
                        history[histIdx] = src[_channelByteBufferOffset + b];
                        histIdx++;
                        if (histIdx >= _windowBytes)
                        {
                            histIdx = 0;
                        }
                    }

                    _historyWriteIndex[ch] = histIdx;

                    // リングバッファの古いバイトから順に LUT 畳み込み
                    float acc = 0f;
                    int readIdx = histIdx;
                    for (int w = 0; w < _windowBytes; w++)
                    {
                        acc += _firLut[w][history[readIdx]];
                        readIdx++;
                        if (readIdx >= _windowBytes)
                        {
                            readIdx = 0;
                        }
                    }

                    float sample = float.IsFinite(acc) ? Math.Clamp(acc, -1.0f, 1.0f) : 0f;
                    buffer[writePos++] = sample;
                }

                _channelByteBufferOffset += _bytesPerPcmSample;
                _channelByteBufferAvailable -= _bytesPerPcmSample;
                _currentPcmFrame++;
                framesProduced++;
            }

            return framesProduced * _channels;
        }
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

        // 残余バイトを先頭へ詰める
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
            // DSDIFF: バイトインターリーブ (ch0, ch1, ..., chN-1)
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

        for (int ch = 0; ch < _channels; ch++)
        {
            Array.Fill(_historyBuffers[ch], DsdSilenceByte);
            _historyWriteIndex[ch] = 0;
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private static FileStream OpenFileStream(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("ファイルパスが指定されていません。", nameof(filePath));
        }

        return new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    private static int ResolveDecimationRatio(int dsdSampleRate)
    {
        int ratio = 32;
        while (ratio < 512 && dsdSampleRate / ratio > 176400)
        {
            ratio *= 2;
        }

        return ratio;
    }

    /// <summary>
    /// Blackman-Harris 窓付き Sinc ローパス FIR 係数を 8-bit バイト単位 LUT（256 エントリ × 窓バイト数）へ事前計算します
    /// </summary>
    private static float[][] BuildFirLookupTable(int tapCount, int decimationRatio, bool isLsbFirst)
    {
        double[] coeffs = new double[tapCount];
        double fc = 0.45 / decimationRatio;
        double half = (tapCount - 1) / 2.0;
        double sum = 0.0;

        for (int i = 0; i < tapCount; i++)
        {
            double x = i - half;
            double sinc = Math.Abs(x) < 1e-12
                ? 2.0 * fc
                : Math.Sin(2.0 * Math.PI * fc * x) / (Math.PI * x);

            // 4-term Blackman-Harris window
            double wArg = 2.0 * Math.PI * i / (tapCount - 1);
            double window = 0.35875
                - 0.48829 * Math.Cos(wArg)
                + 0.14128 * Math.Cos(2.0 * wArg)
                - 0.01168 * Math.Cos(3.0 * wArg);

            coeffs[i] = sinc * window;
            sum += coeffs[i];
        }

        double norm = sum > 0.0 ? SacdGainCorrection / sum : 1.0;
        for (int i = 0; i < tapCount; i++)
        {
            coeffs[i] *= norm;
        }

        int windowBytes = tapCount / 8;
        float[][] lut = new float[windowBytes][];
        for (int w = 0; w < windowBytes; w++)
        {
            float[] table = new float[256];
            int tapBase = w * 8;
            for (int byteVal = 0; byteVal < 256; byteVal++)
            {
                double acc = 0.0;
                for (int bit = 0; bit < 8; bit++)
                {
                    int bitPos = isLsbFirst ? bit : (7 - bit);
                    double sign = ((byteVal >> bitPos) & 1) != 0 ? 1.0 : -1.0;
                    acc += sign * coeffs[tapBase + bit];
                }

                table[byteVal] = (float)acc;
            }

            lut[w] = table;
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
