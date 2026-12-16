using System;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Infrastructure.Audio;
using NAudio.Wave;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Audio;

/// <summary>
/// PositionTrackingSampleProviderのロックフリー再生位置積算、シーク原子リセット、クランプおよびスレッド安全性を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class PositionTrackingSampleProviderTests
{
    private sealed class EndlessTestSampleProvider : ISampleProvider
    {
        public WaveFormat WaveFormat { get; }

        public EndlessTestSampleProvider(int sampleRate = 44100, int channels = 2)
        {
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
        }

        public int Read(float[] buffer, int offset, int count)
        {
            Array.Clear(buffer, offset, count);
            return count;
        }
    }

    /// <summary>
    /// source引数にnullを指定した場合にArgumentNullExceptionがスローされることを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_sourceがnullの場合_ArgumentNullExceptionをスローすること()
    {
        // Arrange, Act & Assert
        Assert.Throws<ArgumentNullException>(() => new PositionTrackingSampleProvider(null!));
    }

    /// <summary>
    /// 通常再生（44.1kHzステレオ）およびリサンプリング環境（96kHz・192kHz）で通過フレーム数に応じた正確な再生時間が積算されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(44100, 2)]
    [InlineData(96000, 2)]
    [InlineData(192000, 2)]
    [InlineData(48000, 1)]
    public void Read_各サンプリングレートとチャンネル数_通過フレーム数から正確な経過時間が積算されること(int sampleRate, int channels)
    {
        // Arrange: 10秒の楽曲に対して2.5秒分のフレームを複数回に分けて読み込む
        var source = new EndlessTestSampleProvider(sampleRate, channels);
        var sut = new PositionTrackingSampleProvider(source, TimeSpan.FromSeconds(10).Ticks);
        int quarterSecondSamples = (sampleRate / 4) * channels;
        var buffer = new float[quarterSecondSamples];

        // Act: 0.25秒 × 10回 = 2.5秒
        for (int i = 0; i < 10; i++)
        {
            int read = sut.Read(buffer, 0, buffer.Length);
            Assert.Equal(buffer.Length, read);
        }

        // Assert
        Assert.InRange(sut.CurrentTime.TotalSeconds, 2.499, 2.501);
        Assert.Equal(TimeSpan.FromSeconds(10), sut.TotalTime);
    }

    /// <summary>
    /// ResetPositionによるシーク後、新しい基準位置から正しく再生時間が積算され、範囲外指定が安全にクランプされることを検証します。
    /// </summary>
    [Fact]
    public void ResetPosition_シーク前後と範囲外指定_基準位置が原子リセットされクランプされること()
    {
        // Arrange
        const int sampleRate = 48000;
        const int channels = 2;
        var total = TimeSpan.FromSeconds(120);
        var source = new EndlessTestSampleProvider(sampleRate, channels);
        var sut = new PositionTrackingSampleProvider(source, total.Ticks);
        var oneSecondBuffer = new float[sampleRate * channels];

        // Act 1: 60秒へシーク後に1秒再生 -> 61秒
        sut.ResetPosition(TimeSpan.FromSeconds(60).Ticks);
        Assert.Equal(TimeSpan.FromSeconds(60), sut.CurrentTime);
        sut.Read(oneSecondBuffer, 0, oneSecondBuffer.Length);
        Assert.InRange(sut.CurrentTime.TotalSeconds, 60.999, 61.001);

        // Act 2: 負値シーク -> 0秒へクランプ
        sut.ResetPosition(-5000);
        Assert.Equal(TimeSpan.Zero, sut.CurrentTime);

        // Act 3: 総時間超過シーク -> 総時間へクランプ
        sut.ResetPosition(TimeSpan.FromSeconds(999).Ticks);
        Assert.Equal(total, sut.CurrentTime);
    }

    /// <summary>
    /// 再生位置が総再生時間を超えるサンプル数を読み込んでもTotalTime上限でクランプされることを検証します。
    /// </summary>
    [Fact]
    public void Read_総再生時間を超過する読み込み時_TotalTime上限でクランプされること()
    {
        // Arrange
        const int sampleRate = 44100;
        const int channels = 2;
        var total = TimeSpan.FromSeconds(1);
        var source = new EndlessTestSampleProvider(sampleRate, channels);
        var sut = new PositionTrackingSampleProvider(source, total.Ticks);
        var twoSecondsBuffer = new float[sampleRate * channels * 2];

        // Act
        sut.Read(twoSecondsBuffer, 0, twoSecondsBuffer.Length);

        // Assert
        Assert.Equal(total, sut.CurrentTime);
    }

    /// <summary>
    /// オーディオスレッドの連続Read、UIスレッドの高頻度CurrentTimeポーリング、シーク（ResetPosition）を同時並行実行しても例外や範囲外値が発生しないことを検証します。
    /// </summary>
    [Fact]
    public async Task ReadおよびResetPosition_高頻度並行アクセス_例外や範囲外値が発生せずロックフリーで動作すること()
    {
        // Arrange
        const int sampleRate = 48000;
        const int channels = 2;
        long totalTicks = TimeSpan.FromMinutes(5).Ticks;
        var source = new EndlessTestSampleProvider(sampleRate, channels);
        var sut = new PositionTrackingSampleProvider(source, totalTicks);
        var syncTimeout = TimeSpan.FromSeconds(10);
        var completionTimeout = TimeSpan.FromSeconds(15);
        using var allReady = new CountdownEvent(3);
        using var startGate = new ManualResetEventSlim(false);
        using var cts = new CancellationTokenSource();

        long readCount = 0;
        long pollCount = 0;
        long seekCount = 0;

        // Act: 3スレッドすべての起動完了を待ってから計測タイマーを開始し、高負荷時の起動遅延による早期キャンセルを防止する
        var audioTask = Task.Factory.StartNew(() =>
        {
            var buf = new float[1024];
            allReady.Signal();
            Assert.True(startGate.Wait(syncTimeout), "オーディオスレッドの開始合図待機がタイムアウトしました。");
            while (!cts.IsCancellationRequested || Interlocked.Read(ref readCount) < 10)
            {
                sut.Read(buf, 0, buf.Length);
                Interlocked.Increment(ref readCount);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        var uiPollTask = Task.Factory.StartNew(() =>
        {
            allReady.Signal();
            Assert.True(startGate.Wait(syncTimeout), "UIポーリングスレッドの開始合図待機がタイムアウトしました。");
            while (!cts.IsCancellationRequested || Interlocked.Read(ref pollCount) < 10)
            {
                long ticks = sut.CurrentTimeTicks;
                Assert.InRange(ticks, 0L, totalTicks);
                Interlocked.Increment(ref pollCount);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        var seekTask = Task.Factory.StartNew(() =>
        {
            long step = 0;
            allReady.Signal();
            Assert.True(startGate.Wait(syncTimeout), "シークスレッドの開始合図待機がタイムアウトしました。");
            while (!cts.IsCancellationRequested || Interlocked.Read(ref seekCount) < 10)
            {
                long target = (step % 300) * TimeSpan.TicksPerSecond;
                sut.ResetPosition(target);
                step++;
                Interlocked.Increment(ref seekCount);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        try
        {
            Assert.True(allReady.Wait(syncTimeout), "並行テストスレッドの起動同期がタイムアウトしました。");
            cts.CancelAfter(TimeSpan.FromMilliseconds(250));
            startGate.Set();
            await Task.WhenAll(audioTask, uiPollTask, seekTask).WaitAsync(completionTimeout);
        }
        finally
        {
            cts.Cancel();
            startGate.Set();
        }

        // Assert
        Assert.True(Interlocked.Read(ref readCount) > 0);
        Assert.True(Interlocked.Read(ref pollCount) > 0);
        Assert.True(Interlocked.Read(ref seekCount) > 0);
    }
}
