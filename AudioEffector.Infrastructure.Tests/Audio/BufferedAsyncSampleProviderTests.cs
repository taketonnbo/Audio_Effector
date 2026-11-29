using System;
using System.Diagnostics;
using System.Threading;
using AudioEffector.Infrastructure.Audio;
using NAudio.Wave;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Audio;

/// <summary>
/// BufferedAsyncSampleProvider の非同期先読み・ラップアラウンド一致・ノンブロッキング動作・シークフラッシュ・EOF検知・破棄安全性を検証するテストクラス
/// </summary>
public sealed class BufferedAsyncSampleProviderTests
{
    private sealed class PatternSampleProvider : ISampleProvider
    {
        private readonly int _totalSamples;
        private readonly int _delayMsPerRead;
        private readonly int _delayAfterSamples;
        private readonly bool _throwOnRead;
        private readonly object _posLock = new();
        private int _position;

        public WaveFormat WaveFormat { get; }

        public int SeekCount { get; private set; }

        public PatternSampleProvider(
            int totalSamples,
            int sampleRate = 8000,
            int channels = 2,
            int delayMsPerRead = 0,
            int delayAfterSamples = 0,
            bool throwOnRead = false)
        {
            _totalSamples = totalSamples;
            _delayMsPerRead = delayMsPerRead;
            _delayAfterSamples = delayAfterSamples;
            _throwOnRead = throwOnRead;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
        }

        public void Seek(TimeSpan targetTime)
        {
            int targetSample = (int)(targetTime.TotalSeconds * WaveFormat.SampleRate) * WaveFormat.Channels;
            targetSample = Math.Clamp(targetSample, 0, _totalSamples);
            lock (_posLock)
            {
                _position = targetSample;
                SeekCount++;
            }
        }

        public int Read(float[] buffer, int offset, int count)
        {
            if (_throwOnRead)
            {
                throw new InvalidOperationException("Simulated decode failure");
            }

            int startPos;
            lock (_posLock)
            {
                startPos = _position;
            }

            if (_delayMsPerRead > 0 && startPos >= _delayAfterSamples)
            {
                Thread.Sleep(_delayMsPerRead);
            }

            lock (_posLock)
            {
                int remaining = _totalSamples - _position;
                if (remaining <= 0)
                {
                    return 0;
                }

                int toRead = Math.Min(count, remaining);
                for (int i = 0; i < toRead; i++)
                {
                    buffer[offset + i] = ValueAt(_position + i);
                }

                _position += toRead;
                return toRead;
            }
        }

        public static float ValueAt(int sampleIndex)
        {
            return ((sampleIndex % 1000) - 500) / 500.0f;
        }
    }

    private sealed class BlockingSampleProvider : ISampleProvider
    {
        private readonly ManualResetEventSlim _releaseEvent;

        public WaveFormat WaveFormat { get; }

        public BlockingSampleProvider(ManualResetEventSlim releaseEvent, int sampleRate = 8000, int channels = 2)
        {
            _releaseEvent = releaseEvent;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
        }

        public int Read(float[] buffer, int offset, int count)
        {
            _releaseEvent.Wait(2000);
            return 0;
        }
    }

    /// <summary>
    /// source に null を渡した場合に ArgumentNullException がスローされることを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_sourceがnullの場合_ArgumentNullExceptionをスローすること()
    {
        // Arrange, Act & Assert
        Assert.Throws<ArgumentNullException>(() => new BufferedAsyncSampleProvider(null!));
    }

    /// <summary>
    /// バッファ容量を超える長尺ストリームを連続読み出ししても、全サンプルがビット完全一致し末尾で 0 を返すことを検証します。
    /// </summary>
    [Fact]
    public void Read_リングバッファ周回を伴う連続読み出し_上流サンプルと完全一致し末尾でEOFとなること()
    {
        // Arrange: 8kHz 2ch (16,000 samples/sec)、バッファ 0.5 秒 (8,000 samples) に対し 2.0 秒分 (32,000 samples) を連続読み出し
        const int sampleRate = 8000;
        const int channels = 2;
        const int totalSamples = sampleRate * channels * 2;
        var source = new PatternSampleProvider(totalSamples, sampleRate, channels);
        using var sut = new BufferedAsyncSampleProvider(source, source.Seek, bufferDurationSeconds: 0.5);

        Assert.True(sut.Prime(minSamples: 4000, timeoutMs: 2000));

        var actual = new float[totalSamples];
        var chunk = new float[1024];
        int totalRead = 0;

        // Act
        int guard = 0;
        while (guard++ < 500)
        {
            int read = sut.Read(chunk, 0, chunk.Length);
            if (read == 0)
            {
                break;
            }

            Array.Copy(chunk, 0, actual, totalRead, read);
            totalRead += read;
            if (sut.BufferedSamples < 2048 && !sut.IsDrainedToEnd)
            {
                Thread.Sleep(5);
            }
        }

        // Assert
        Assert.Equal(totalSamples, totalRead);
        Assert.True(sut.IsDrainedToEnd);
        for (int i = 0; i < totalSamples; i++)
        {
            Assert.Equal(PatternSampleProvider.ValueAt(i), actual[i]);
        }
    }

    /// <summary>
    /// 上流プロバイダに人為的なディスク I/O 遅延を挿入しても、先読みバッファ内の PCM により Read() がノンブロッキングで即座に返ることを検証します。
    /// </summary>
    [Fact]
    public void Read_上流に人為的遅延がある場合_先読みバッファからノンブロッキングで返却されること()
    {
        // Arrange: 最初の 16,000 サンプル（1秒分）は即座に先読みされ、その後 250ms ブロックする上流プロバイダ
        const int sampleRate = 8000;
        const int channels = 2;
        const int totalSamples = sampleRate * channels * 3;
        var source = new PatternSampleProvider(
            totalSamples,
            sampleRate,
            channels,
            delayMsPerRead: 250,
            delayAfterSamples: sampleRate * channels);
        using var sut = new BufferedAsyncSampleProvider(source, source.Seek, bufferDurationSeconds: 2.0);

        Assert.True(sut.Prime(minSamples: 8000, timeoutMs: 2000));

        var readBuffer = new float[2048];
        var sw = Stopwatch.StartNew();

        // Act: 遅延区間突入中でも先読み済みバッファから 2048 サンプルを読み出す
        int read = sut.Read(readBuffer, 0, readBuffer.Length);
        sw.Stop();

        // Assert: 250ms の上流遅延にブロックされず 50ms 未満で完了する
        Assert.Equal(readBuffer.Length, read);
        Assert.True(sw.ElapsedMilliseconds < 50, $"Read() が想定以上にブロックしました: {sw.ElapsedMilliseconds}ms");
        Assert.Equal(0, sut.UnderrunCount);
    }

    /// <summary>
    /// バッファ枯渇（アンダーラン）時に Read() がブロックせず無音（0.0f）を返し、UnderrunCount が加算されることを検証します。
    /// </summary>
    [Fact]
    public void Read_バッファ枯渇時_ブロックせず無音を返しUnderrunCountが加算されること()
    {
        // Arrange: 上流がずっとブロックして 1 サンプルも供給されない状態
        using var releaseEvent = new ManualResetEventSlim(false);
        var source = new BlockingSampleProvider(releaseEvent);
        using var sut = new BufferedAsyncSampleProvider(source, bufferDurationSeconds: 0.5);

        var buffer = new float[512];
        Array.Fill(buffer, 0.75f);

        // Act
        var sw = Stopwatch.StartNew();
        int read = sut.Read(buffer, 0, buffer.Length);
        sw.Stop();
        releaseEvent.Set();

        // Assert
        Assert.Equal(buffer.Length, read);
        Assert.True(sw.ElapsedMilliseconds < 50);
        Assert.Equal(1, sut.UnderrunCount);
        Assert.All(buffer, sample => Assert.Equal(0.0f, sample));
    }

    /// <summary>
    /// Seek() 呼び出し時にリングバッファがフラッシュされ、新位置のサンプルが読み出されることおよびシーク中無音補填が UnderrunCount へ計上されないことを検証します。
    /// </summary>
    [Fact]
    public void Seek_シーク要求時_バッファがフラッシュされ新位置のサンプルが読み出されること()
    {
        // Arrange: 8kHz 2ch 4秒分 (64,000 samples)
        const int sampleRate = 8000;
        const int channels = 2;
        const int totalSamples = sampleRate * channels * 4;
        var source = new PatternSampleProvider(totalSamples, sampleRate, channels);
        using var sut = new BufferedAsyncSampleProvider(source, source.Seek, bufferDurationSeconds: 2.0);
        Assert.True(sut.Prime(minSamples: 4000, timeoutMs: 2000));

        // Act: 2.0 秒位置（sampleIndex = 32,000）へシーク
        sut.Seek(TimeSpan.FromSeconds(2.0));

        // シーク直後に Read してもユーザー操作起因のため UnderrunCount は増加しない
        var immediateProbe = new float[128];
        sut.Read(immediateProbe, 0, immediateProbe.Length);
        Assert.Equal(0, sut.UnderrunCount);

        // 再度 2.0 秒へシークし、プライミング後に先頭サンプルを確認
        sut.Seek(TimeSpan.FromSeconds(2.0));
        Assert.True(sut.Prime(minSamples: 1024, timeoutMs: 2000));

        var afterSeek = new float[1024];
        int read = sut.Read(afterSeek, 0, afterSeek.Length);

        // Assert
        Assert.Equal(afterSeek.Length, read);
        int expectedStartIndex = sampleRate * channels * 2;
        for (int i = 0; i < afterSeek.Length; i++)
        {
            Assert.Equal(PatternSampleProvider.ValueAt(expectedStartIndex + i), afterSeek[i]);
        }
        Assert.True(source.SeekCount >= 2);
    }

    /// <summary>
    /// バッファ容量未満の短尺音源で全サンプルが欠損なく読み出された直後に 0（EOF）が返ることを検証します。
    /// </summary>
    [Fact]
    public void Read_短尺音源の場合_全サンプル読み切り直後にEOFを返すこと()
    {
        // Arrange: わずか 300 サンプルの短尺音源
        const int totalSamples = 300;
        var source = new PatternSampleProvider(totalSamples, sampleRate: 8000, channels: 2);
        using var sut = new BufferedAsyncSampleProvider(source, source.Seek, bufferDurationSeconds: 1.0);
        Assert.True(sut.Prime(minSamples: 4000, timeoutMs: 2000));

        var buffer = new float[1024];

        // Act
        int firstRead = sut.Read(buffer, 0, buffer.Length);
        int secondRead = sut.Read(buffer, 0, buffer.Length);

        // Assert
        Assert.Equal(totalSamples, firstRead);
        Assert.Equal(0, secondRead);
        Assert.True(sut.IsDrainedToEnd);
        for (int i = 0; i < totalSamples; i++)
        {
            Assert.Equal(PatternSampleProvider.ValueAt(i), buffer[i]);
        }
    }

    /// <summary>
    /// 上流の Read() で例外が発生してもデコードスレッドがクラッシュせず安全に EOF へ遷移することを検証します。
    /// </summary>
    [Fact]
    public void Read_上流デコード例外発生時_安全にEOFへ遷移しコールバック通知されること()
    {
        // Arrange
        Exception? capturedException = null;
        var source = new PatternSampleProvider(totalSamples: 8000, throwOnRead: true);
        using var sut = new BufferedAsyncSampleProvider(
            source,
            bufferDurationSeconds: 0.5,
            decodeErrorCallback: ex => capturedException = ex);

        Assert.True(sut.Prime(minSamples: 1024, timeoutMs: 2000));
        var buffer = new float[256];

        // Act
        int read = sut.Read(buffer, 0, buffer.Length);

        // Assert
        Assert.Equal(0, read);
        Assert.True(sut.IsDrainedToEnd);
        Assert.IsType<InvalidOperationException>(capturedException);
    }

    /// <summary>
    /// 連続生成・破棄および二重 Dispose を行ってもデッドロックや例外が発生しないことを検証します。
    /// </summary>
    [Fact]
    public void Dispose_連続生成破棄および二重Dispose_例外やデッドロックなく完了すること()
    {
        // Arrange & Act
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 20; i++)
        {
            var source = new PatternSampleProvider(totalSamples: 16000, sampleRate: 8000, channels: 2);
            var sut = new BufferedAsyncSampleProvider(source, source.Seek, bufferDurationSeconds: 0.5);
            sut.Prime(minSamples: 512, timeoutMs: 500);
            sut.Dispose();
            sut.Dispose(); // 二重 Dispose 冪等性確認
        }
        sw.Stop();

        // Assert: 20 回の生成・破棄が十分短時間で完了すること
        Assert.True(sw.ElapsedMilliseconds < 5000, $"連続 Dispose が想定以上に遅延しました: {sw.ElapsedMilliseconds}ms");
    }

    /// <summary>
    /// キャンセル済みトークンで Prime() を呼んだ場合に待機せず即座に false を返すことを検証します。
    /// </summary>
    [Fact]
    public void Prime_キャンセル済みトークン指定時_即座にfalseを返すこと()
    {
        // Arrange
        using var releaseEvent = new ManualResetEventSlim(false);
        var source = new BlockingSampleProvider(releaseEvent);
        using var sut = new BufferedAsyncSampleProvider(source, bufferDurationSeconds: 0.5);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        var sw = Stopwatch.StartNew();
        bool result = sut.Prime(minSamples: 4000, timeoutMs: 1000, cancellationToken: cts.Token);
        sw.Stop();
        releaseEvent.Set();

        // Assert
        Assert.False(result);
        Assert.True(sw.ElapsedMilliseconds < 100);
    }

    /// <summary>
    /// NAudio の WaveBuffer（実体型 byte[] の float[] エイリアス）を渡して Read() しても ArrayTypeMismatchException を起こさず正しく読み出せることを検証します。
    /// </summary>
    [Fact]
    public void Read_NAudioのWaveBuffer経由で呼び出した場合_例外なくサンプルが読み出せること()
    {
        // Arrange
        const int totalSamples = 4096;
        var source = new PatternSampleProvider(totalSamples, sampleRate: 8000, channels: 2);
        using var sut = new BufferedAsyncSampleProvider(source, source.Seek, bufferDurationSeconds: 1.0);
        Assert.True(sut.Prime(minSamples: 2048, timeoutMs: 2000));

        var byteBacking = new byte[1024 * sizeof(float)];
        var waveBuffer = new WaveBuffer(byteBacking);

        // Act
        int read = sut.Read(waveBuffer.FloatBuffer, 0, 1024);

        // Assert
        Assert.Equal(1024, read);
        for (int i = 0; i < read; i++)
        {
            Assert.Equal(PatternSampleProvider.ValueAt(i), waveBuffer.FloatBuffer[i]);
        }
    }
}
