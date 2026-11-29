using System;
using System.Diagnostics;
using System.Threading;
using NAudio.Wave;
using NLog;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// 専用バックグラウンドスレッドで上流 <see cref="ISampleProvider"/> から PCM データを非同期先読みし、
/// オーディオスレッドの <see cref="Read"/> 呼び出しから同期ディスク I/O およびデコード処理を分離するリングバッファプロバイダー
/// </summary>
public sealed class BufferedAsyncSampleProvider : ISampleProvider, IDisposable
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    /// <summary>
    /// 既定の先読みリングバッファ保持時間（秒）
    /// </summary>
    public const double DefaultBufferDurationSeconds = 3.0;

    /// <summary>
    /// 先読みリングバッファの最小保持時間（秒）
    /// </summary>
    public const double MinBufferDurationSeconds = 0.5;

    /// <summary>
    /// 先読みリングバッファの最大保持時間（秒）
    /// </summary>
    public const double MaxBufferDurationSeconds = 10.0;

    /// <summary>
    /// 再生開始前の既定プライミング時間（ミリ秒）
    /// </summary>
    public const int DefaultPrimeDurationMs = 200;

    /// <summary>
    /// 再生開始前の既定プライミング待機タイムアウト（ミリ秒）
    /// </summary>
    public const int DefaultPrimeTimeoutMs = 500;

    /// <summary>
    /// バックグラウンドデコード 1 回あたりの目標読み込み時間（ミリ秒）
    /// </summary>
    public const int DecodeChunkDurationMs = 100;

    /// <summary>
    /// リングバッファの最大サンプル数上限（float 4,194,304 要素 ≒ 16MB）
    /// </summary>
    public const int MaxBufferSamples = 4 * 1024 * 1024;

    /// <summary>
    /// <see cref="Dispose"/> 時のバックグラウンドスレッド終了待機タイムアウト（ミリ秒）
    /// </summary>
    public const int DisposeJoinTimeoutMs = 500;

    private const int MinDecodeChunkSamples = 1024;
    private const int MaxDecodeChunkSamples = 65536;

    private readonly ISampleProvider _source;
    private readonly Action<TimeSpan>? _seekAction;
    private readonly Action<Exception>? _decodeErrorCallback;
    private readonly object _ringLock = new();
    private readonly float[] _ringBuffer;
    private readonly float[] _decodeScratch;
    private readonly int _capacity;
    private readonly int _channels;
    private readonly AutoResetEvent _spaceAvailableEvent = new(true);
    private readonly ManualResetEventSlim _dataAvailableEvent = new(false);
    private readonly Thread _decodeThread;

    private int _readIndex;
    private int _writeIndex;
    private int _bufferedSamples;
    private int _seekEpoch;
    private bool _hasPendingSeek;
    private TimeSpan _pendingSeekTarget;
    private bool _awaitingPostSeekChunk;
    private bool _sourceEof;
    private bool _drainedToEnd;
    private long _underrunCount;
    private int _disposedFlag;

    /// <summary>
    /// 波形フォーマット
    /// </summary>
    public WaveFormat WaveFormat { get; }

    /// <summary>
    /// リングバッファの総容量（float サンプル数）
    /// </summary>
    public int CapacitySamples => _capacity;

    /// <summary>
    /// 現在リングバッファ内に蓄積されている未再生サンプル数
    /// </summary>
    public int BufferedSamples
    {
        get
        {
            lock (_ringLock)
            {
                return _bufferedSamples;
            }
        }
    }

    /// <summary>
    /// 通常再生中に発生したバッファ枯渇（アンダーラン）回数（シーク進行中の無音補填は除外）
    /// </summary>
    public long UnderrunCount => Interlocked.Read(ref _underrunCount);

    /// <summary>
    /// 上流がストリーム末尾（EOF）に到達し、かつリングバッファ内の残余サンプルをすべて消費し終えたかどうか
    /// </summary>
    public bool IsDrainedToEnd
    {
        get
        {
            lock (_ringLock)
            {
                return _drainedToEnd;
            }
        }
    }

    /// <summary>
    /// <see cref="BufferedAsyncSampleProvider"/> の新しいインスタンスを初期化し、バックグラウンド先読みスレッドを開始します
    /// </summary>
    /// <param name="source">上流のサンプルプロバイダー</param>
    /// <param name="seekAction">バックグラウンドスレッド上で実行する上流シーク処理（省略可）</param>
    /// <param name="bufferDurationSeconds">先読みリングバッファの保持時間（秒）</param>
    /// <param name="decodeErrorCallback">上流デコード例外発生時の通知コールバック（省略可）</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> が null の場合</exception>
    public BufferedAsyncSampleProvider(
        ISampleProvider source,
        Action<TimeSpan>? seekAction = null,
        double bufferDurationSeconds = DefaultBufferDurationSeconds,
        Action<Exception>? decodeErrorCallback = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _seekAction = seekAction;
        _decodeErrorCallback = decodeErrorCallback;
        WaveFormat = source.WaveFormat;
        _channels = Math.Max(1, WaveFormat.Channels);

        double clampedDuration = Math.Clamp(bufferDurationSeconds, MinBufferDurationSeconds, MaxBufferDurationSeconds);
        long rawCapacity = (long)Math.Ceiling(WaveFormat.SampleRate * (double)_channels * clampedDuration);
        int maxAlignedCapacity = (MaxBufferSamples / _channels) * _channels;
        int minAlignedCapacity = Math.Max(_channels * 1024, _channels);
        long alignedCapacity = ((rawCapacity + _channels - 1) / _channels) * _channels;
        _capacity = (int)Math.Clamp(alignedCapacity, minAlignedCapacity, Math.Max(minAlignedCapacity, maxAlignedCapacity));

        int rawChunk = (int)Math.Ceiling(WaveFormat.SampleRate * (double)_channels * DecodeChunkDurationMs / 1000.0);
        int alignedChunk = ((rawChunk + _channels - 1) / _channels) * _channels;
        int chunkSize = Math.Clamp(alignedChunk, MinDecodeChunkSamples, Math.Min(MaxDecodeChunkSamples, _capacity));
        chunkSize = Math.Max(_channels, (chunkSize / _channels) * _channels);

        _ringBuffer = new float[_capacity];
        _decodeScratch = new float[chunkSize];

        _decodeThread = new Thread(DecodeLoop)
        {
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal,
            Name = "AudioReadAheadDecoder"
        };
        _decodeThread.Start();
    }

    /// <summary>
    /// 再生開始前にリングバッファへ最小限の初期 PCM データを事前充填します（呼び出し元ロック外での実行を推奨）
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン</param>
    /// <returns>目標サンプル数または EOF に到達した場合は <see langword="true"/>、タイムアウト・キャンセル・破棄時は <see langword="false"/></returns>
    public bool Prime(CancellationToken cancellationToken = default)
    {
        return Prime(shouldCancel: null, cancellationToken);
    }

    /// <summary>
    /// 再生開始前にリングバッファへ最小限の初期 PCM データを事前充填します（呼び出し元ロック外での実行を推奨）
    /// </summary>
    /// <param name="shouldCancel">呼び出し側の追い越しキャンセル等を判定する任意述語</param>
    /// <param name="cancellationToken">キャンセル要求トークン</param>
    /// <returns>目標サンプル数または EOF に到達した場合は <see langword="true"/>、タイムアウト・キャンセル・破棄時は <see langword="false"/></returns>
    public bool Prime(Func<bool>? shouldCancel, CancellationToken cancellationToken = default)
    {
        int defaultMinSamples = (int)Math.Ceiling(WaveFormat.SampleRate * (double)_channels * DefaultPrimeDurationMs / 1000.0);
        defaultMinSamples = Math.Clamp(defaultMinSamples, _channels, _capacity);
        return Prime(defaultMinSamples, DefaultPrimeTimeoutMs, shouldCancel, cancellationToken);
    }

    /// <summary>
    /// 再生開始前にリングバッファへ指定サンプル数（または EOF まで）の初期 PCM データを事前充填します
    /// </summary>
    /// <param name="minSamples">待機目標サンプル数</param>
    /// <param name="timeoutMs">最大待機時間（ミリ秒）</param>
    /// <param name="cancellationToken">キャンセル要求トークン</param>
    /// <returns>目標サンプル数または EOF に到達した場合は <see langword="true"/>、タイムアウト・キャンセル・破棄時は <see langword="false"/></returns>
    public bool Prime(int minSamples, int timeoutMs = DefaultPrimeTimeoutMs, CancellationToken cancellationToken = default)
    {
        return Prime(minSamples, timeoutMs, shouldCancel: null, cancellationToken);
    }

    /// <summary>
    /// 再生開始前にリングバッファへ指定サンプル数（または EOF まで）の初期 PCM データを事前充填します
    /// </summary>
    /// <param name="minSamples">待機目標サンプル数</param>
    /// <param name="timeoutMs">最大待機時間（ミリ秒）</param>
    /// <param name="shouldCancel">呼び出し側の追い越しキャンセル等を判定する任意述語</param>
    /// <param name="cancellationToken">キャンセル要求トークン</param>
    /// <returns>目標サンプル数または EOF に到達した場合は <see langword="true"/>、タイムアウト・キャンセル・破棄時は <see langword="false"/></returns>
    public bool Prime(
        int minSamples,
        int timeoutMs,
        Func<bool>? shouldCancel,
        CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return false;
        }

        int targetSamples = Math.Clamp(minSamples, 1, _capacity);
        int clampedTimeoutMs = Math.Max(0, timeoutMs);
        var stopwatch = Stopwatch.StartNew();

        while (true)
        {
            if (Volatile.Read(ref _disposedFlag) != 0 || cancellationToken.IsCancellationRequested || (shouldCancel?.Invoke() ?? false))
            {
                return false;
            }

            lock (_ringLock)
            {
                if (_bufferedSamples >= targetSamples || (_sourceEof && !_hasPendingSeek))
                {
                    return true;
                }
            }

            int remainingMs = clampedTimeoutMs - (int)stopwatch.ElapsedMilliseconds;
            if (remainingMs <= 0)
            {
                return false;
            }

            try
            {
                _dataAvailableEvent.Wait(Math.Min(remainingMs, 15), cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }

            // 目標未達のままシグナルされた場合は少し待って再判定
            lock (_ringLock)
            {
                if (_bufferedSamples >= targetSamples || (_sourceEof && !_hasPendingSeek))
                {
                    return true;
                }
            }

            if (stopwatch.ElapsedMilliseconds < clampedTimeoutMs && !cancellationToken.IsCancellationRequested)
            {
                Thread.Sleep(2);
            }
        }
    }

    /// <summary>
    /// リングバッファを即座にフラッシュし、バックグラウンドデコードスレッドへ指定時間位置へのシークを要求します
    /// </summary>
    /// <param name="targetTime">シーク先の再生時間位置</param>
    public void Seek(TimeSpan targetTime)
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        TimeSpan normalizedTarget = targetTime < TimeSpan.Zero ? TimeSpan.Zero : targetTime;

        lock (_ringLock)
        {
            _pendingSeekTarget = normalizedTarget;
            _hasPendingSeek = true;
            _awaitingPostSeekChunk = true;
            unchecked
            {
                _seekEpoch++;
            }
            _readIndex = 0;
            _writeIndex = 0;
            _bufferedSamples = 0;
            _sourceEof = false;
            _drainedToEnd = false;
            TryResetDataAvailable();
        }

        SignalSpaceAvailable();
    }

    /// <summary>
    /// リングバッファからオーディオサンプルをノンブロッキングかつゼロアロケーションで読み出します
    /// </summary>
    /// <param name="buffer">読み込み先バッファ</param>
    /// <param name="offset">書き込み開始オフセット</param>
    /// <param name="count">要求サンプル数</param>
    /// <returns>読み込んだサンプル数（EOF かつ残余 0 の場合は 0）</returns>
    public int Read(float[] buffer, int offset, int count)
    {
        if (buffer == null || count <= 0 || Volatile.Read(ref _disposedFlag) != 0)
        {
            return 0;
        }

        int copied = 0;
        bool shouldReturnEof = false;
        bool isUnderrun = false;

        lock (_ringLock)
        {
            if (_bufferedSamples > 0)
            {
                copied = Math.Min(count, _bufferedSamples);
                int firstPart = Math.Min(copied, _capacity - _readIndex);
                // NAudio の WaveBuffer（実体型 byte[] の float[] エイリアス）でも ArrayTypeMismatchException を起こさないよう Buffer.BlockCopy を使用する
                Buffer.BlockCopy(
                    _ringBuffer,
                    _readIndex * sizeof(float),
                    buffer,
                    offset * sizeof(float),
                    firstPart * sizeof(float));

                int secondPart = copied - firstPart;
                if (secondPart > 0)
                {
                    Buffer.BlockCopy(
                        _ringBuffer,
                        0,
                        buffer,
                        (offset + firstPart) * sizeof(float),
                        secondPart * sizeof(float));
                }

                _readIndex = (_readIndex + copied) % _capacity;
                _bufferedSamples -= copied;
            }

            if (copied < count)
            {
                if (_sourceEof && !_hasPendingSeek)
                {
                    shouldReturnEof = true;
                    if (_bufferedSamples == 0)
                    {
                        _drainedToEnd = true;
                    }
                }
                else
                {
                    // シーク進行中またはシーク直後の初回チャンク到達前はユーザー操作起因のため UnderrunCount へ計上しない
                    isUnderrun = !_hasPendingSeek && !_awaitingPostSeekChunk;
                }
            }
        }

        if (copied > 0)
        {
            SignalSpaceAvailable();
        }

        if (shouldReturnEof)
        {
            return copied;
        }

        if (copied < count)
        {
            int clearStart = offset + copied;
            int clearEnd = offset + count;
            for (int i = clearStart; i < clearEnd; i++)
            {
                buffer[i] = 0.0f;
            }

            if (isUnderrun)
            {
                Interlocked.Increment(ref _underrunCount);
            }
            return count;
        }

        return copied;
    }

    private void DecodeLoop()
    {
        try
        {
            DecodeLoopCore();
        }
        catch (ObjectDisposedException)
        {
            // Dispose との競合時は安全に終了
        }
        catch (Exception ex)
        {
            if (Volatile.Read(ref _disposedFlag) == 0)
            {
                Logger.Warn(ex, "非同期先読みデコードスレッドで予期しない例外が発生したため終了します。");
            }
        }
    }

    private void DecodeLoopCore()
    {
        while (Volatile.Read(ref _disposedFlag) == 0)
        {
            bool doSeek = false;
            TimeSpan seekTarget = TimeSpan.Zero;
            int capturedEpoch;
            int freeSpace;
            bool eof;

            lock (_ringLock)
            {
                capturedEpoch = _seekEpoch;
                if (_hasPendingSeek)
                {
                    doSeek = true;
                    seekTarget = _pendingSeekTarget;
                    _hasPendingSeek = false;
                }

                freeSpace = _capacity - _bufferedSamples;
                eof = _sourceEof;
            }

            if (doSeek)
            {
                try
                {
                    _seekAction?.Invoke(seekTarget);
                }
                catch (Exception ex)
                {
                    HandleDecodeException(ex, capturedEpoch);
                    continue;
                }

                // シーク実行直後に別シークが積まれていればそちらを優先
                continue;
            }

            if (eof || freeSpace <= 0)
            {
                WaitForSpaceOrSignal();
                continue;
            }

            int toRead = Math.Min(freeSpace, _decodeScratch.Length);
            toRead = (toRead / _channels) * _channels;
            if (toRead <= 0)
            {
                WaitForSpaceOrSignal();
                continue;
            }

            int read;
            try
            {
                read = _source.Read(_decodeScratch, 0, toRead);
            }
            catch (Exception ex)
            {
                HandleDecodeException(ex, capturedEpoch);
                continue;
            }

            if (Volatile.Read(ref _disposedFlag) != 0)
            {
                break;
            }

            lock (_ringLock)
            {
                // 上流読み込み中にシークが発生していた場合は旧データを破棄して再ループ
                if (_seekEpoch != capturedEpoch)
                {
                    continue;
                }

                if (read <= 0)
                {
                    _sourceEof = true;
                    _awaitingPostSeekChunk = false;
                    if (_bufferedSamples == 0)
                    {
                        _drainedToEnd = true;
                    }
                    TrySetDataAvailable();
                    continue;
                }

                int writable = Math.Min(read, _capacity - _bufferedSamples);
                if (writable > 0)
                {
                    int firstPart = Math.Min(writable, _capacity - _writeIndex);
                    Array.Copy(_decodeScratch, 0, _ringBuffer, _writeIndex, firstPart);

                    int secondPart = writable - firstPart;
                    if (secondPart > 0)
                    {
                        Array.Copy(_decodeScratch, firstPart, _ringBuffer, 0, secondPart);
                    }

                    _writeIndex = (_writeIndex + writable) % _capacity;
                    _bufferedSamples += writable;
                    _awaitingPostSeekChunk = false;
                    TrySetDataAvailable();
                }
            }
        }
    }

    private void HandleDecodeException(Exception ex, int capturedEpoch)
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        Logger.Warn(ex, "非同期先読みデコード中に例外が発生したため、安全にストリーム末尾へ遷移します。");
        _decodeErrorCallback?.Invoke(ex);

        lock (_ringLock)
        {
            if (_seekEpoch == capturedEpoch)
            {
                _sourceEof = true;
                _awaitingPostSeekChunk = false;
                if (_bufferedSamples == 0)
                {
                    _drainedToEnd = true;
                }
                TrySetDataAvailable();
            }
        }
    }

    private void TrySetDataAvailable()
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        try
        {
            _dataAvailableEvent.Set();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void TryResetDataAvailable()
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        try
        {
            _dataAvailableEvent.Reset();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void WaitForSpaceOrSignal()
    {
        try
        {
            _spaceAvailableEvent.WaitOne(20);
        }
        catch (ObjectDisposedException)
        {
            // Dispose 競合時は安全に抜ける
        }
    }

    private void SignalSpaceAvailable()
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        try
        {
            _spaceAvailableEvent.Set();
        }
        catch (ObjectDisposedException)
        {
            // Dispose 競合時は無視
        }
    }

    /// <summary>
    /// バックグラウンド先読みスレッドを安全に停止し、同期リソースを解放します
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
        {
            return;
        }

        try
        {
            _spaceAvailableEvent.Set();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            _dataAvailableEvent.Set();
        }
        catch (ObjectDisposedException)
        {
        }

        if (_decodeThread.IsAlive && Thread.CurrentThread != _decodeThread)
        {
            _decodeThread.Join(DisposeJoinTimeoutMs);
        }

        _spaceAvailableEvent.Dispose();
        _dataAvailableEvent.Dispose();
    }
}
