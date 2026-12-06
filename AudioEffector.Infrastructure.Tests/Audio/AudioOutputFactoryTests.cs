using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Audio;
using NAudio.Wave;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Audio;

/// <summary>
/// AudioOutputFactory の WASAPI 優先初期化・WaveOutEvent 自動フォールバック・レイテンシ境界正規化および
/// AudioService での出力デバイス異常停止時の非同期クリーンアップを検証するテストクラス
/// </summary>
public sealed class AudioOutputFactoryTests : IDisposable
{
    private readonly string? _tempWavPath;

    public AudioOutputFactoryTests()
    {
        string path = Path.Combine(Path.GetTempPath(), $"AudioOutputFactoryTest_{Guid.NewGuid():N}.wav");
        var format = new WaveFormat(44100, 16, 2);
        using (var writer = new WaveFileWriter(path, format))
        {
            int byteCount = (int)(format.AverageBytesPerSecond * 0.5);
            byteCount -= byteCount % format.BlockAlign;
            writer.Write(new byte[byteCount], 0, byteCount);
        }

        _tempWavPath = path;
    }

    public void Dispose()
    {
        if (_tempWavPath != null && File.Exists(_tempWavPath))
        {
            try
            {
                File.Delete(_tempWavPath);
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed class DummySampleProvider : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

        public int Read(float[] buffer, int offset, int count) => 0;
    }

    private sealed class FakeWavePlayer : IWavePlayer
    {
        private readonly bool _throwOnInit;
        private readonly bool _throwOnStopOrDispose;
        private volatile bool _disposed;

        public FakeWavePlayer(bool throwOnInit = false, bool throwOnStopOrDispose = false)
        {
            _throwOnInit = throwOnInit;
            _throwOnStopOrDispose = throwOnStopOrDispose;
        }

        public float Volume { get; set; } = 1.0f;

        public NAudio.Wave.PlaybackState PlaybackState { get; private set; } = NAudio.Wave.PlaybackState.Stopped;

        public WaveFormat OutputWaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

        public bool InitCalled { get; private set; }

        public bool Disposed => _disposed;

        public event EventHandler<StoppedEventArgs>? PlaybackStopped;

        public void Init(IWaveProvider waveProvider)
        {
            InitCalled = true;
            if (_throwOnInit)
            {
                throw new InvalidOperationException("Simulated Init failure");
            }
        }

        public void Play()
        {
            PlaybackState = NAudio.Wave.PlaybackState.Playing;
        }

        public void Pause()
        {
            PlaybackState = NAudio.Wave.PlaybackState.Paused;
        }

        public void Stop()
        {
            PlaybackState = NAudio.Wave.PlaybackState.Stopped;
            if (_throwOnStopOrDispose)
            {
                throw new InvalidOperationException("Simulated Stop failure");
            }
        }

        public void RaisePlaybackStopped(Exception? exception)
        {
            PlaybackState = NAudio.Wave.PlaybackState.Stopped;
            PlaybackStopped?.Invoke(this, new StoppedEventArgs(exception));
        }

        public void Dispose()
        {
            _disposed = true;
            if (_throwOnStopOrDispose)
            {
                throw new InvalidOperationException("Simulated Dispose failure");
            }
        }
    }

    /// <summary>
    /// コンストラクタに null デリゲートを渡した場合に ArgumentNullException がスローされることを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_デリゲートがnullの場合_ArgumentNullExceptionをスローすること()
    {
        // Arrange, Act & Assert
        Assert.Throws<ArgumentNullException>(() => new AudioOutputFactory(null!, _ => new FakeWavePlayer()));
        Assert.Throws<ArgumentNullException>(() => new AudioOutputFactory(_ => new FakeWavePlayer(), null!));
    }

    /// <summary>
    /// CreateAndInitOutputDevice に null の sourceProvider を渡した場合に ArgumentNullException がスローされることを検証します。
    /// </summary>
    [Fact]
    public void CreateAndInitOutputDevice_sourceProviderがnullの場合_ArgumentNullExceptionをスローすること()
    {
        // Arrange
        var sut = new AudioOutputFactory(_ => new FakeWavePlayer(), _ => new FakeWavePlayer());

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => sut.CreateAndInitOutputDevice(null!, 100));
    }

    /// <summary>
    /// NormalizeLatencyMs が 0・負数・最小未満・最大超過・標準値を安全に正規化することを検証します。
    /// </summary>
    [Theory]
    [InlineData(-100, AudioOutputFactory.DefaultOutputLatencyMs)]
    [InlineData(0, AudioOutputFactory.DefaultOutputLatencyMs)]
    [InlineData(5, AudioOutputFactory.MinOutputLatencyMs)]
    [InlineData(20, 20)]
    [InlineData(50, 50)]
    [InlineData(100, 100)]
    [InlineData(200, 200)]
    [InlineData(300, 300)]
    [InlineData(500, 500)]
    [InlineData(2000, AudioOutputFactory.MaxOutputLatencyMs)]
    public void NormalizeLatencyMs_各境界値指定時_安全な範囲へ正規化されること(int input, int expected)
    {
        // Arrange & Act
        int actual = AudioOutputFactory.NormalizeLatencyMs(input);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// WASAPI 生成・初期化が正常に完了した場合、WasapiSharedEventSync がフォールバックなしで返却されることを検証します。
    /// </summary>
    [Fact]
    public void CreateAndInitOutputDevice_WASAPI初期化成功時_WasapiSharedEventSyncをフォールバックなしで返すこと()
    {
        // Arrange
        int capturedLatency = -1;
        bool waveOutCalled = false;
        using var wasapiPlayer = new FakeWavePlayer();
        var sut = new AudioOutputFactory(
            latency =>
            {
                capturedLatency = latency;
                return wasapiPlayer;
            },
            _ =>
            {
                waveOutCalled = true;
                return new FakeWavePlayer();
            });

        // Act
        AudioOutputCreationResult result = sut.CreateAndInitOutputDevice(new DummySampleProvider(), 200);

        // Assert
        Assert.Same(wasapiPlayer, result.OutputDevice);
        Assert.Equal(AudioOutputBackend.WasapiSharedEventSync, result.Backend);
        Assert.False(result.IsFallback);
        Assert.Null(result.FallbackReason);
        Assert.True(wasapiPlayer.InitCalled);
        Assert.False(wasapiPlayer.Disposed);
        Assert.Equal(200, capturedLatency);
        Assert.False(waveOutCalled);
    }

    /// <summary>
    /// WASAPI の Init で例外が発生した場合、失敗した WASAPI デバイスが破棄されて WaveOutEvent へ自動フォールバックすることを検証します。
    /// </summary>
    [Fact]
    public void CreateAndInitOutputDevice_WASAPIのInit失敗時_破棄したうえでWaveOutEventへ自動フォールバックすること()
    {
        // Arrange
        using var failingWasapi = new FakeWavePlayer(throwOnInit: true);
        using var fallbackWaveOut = new FakeWavePlayer();
        int fallbackLatency = -1;
        var sut = new AudioOutputFactory(
            _ => failingWasapi,
            latency =>
            {
                fallbackLatency = latency;
                return fallbackWaveOut;
            });

        // Act
        AudioOutputCreationResult result = sut.CreateAndInitOutputDevice(new DummySampleProvider(), 100);

        // Assert
        Assert.True(failingWasapi.Disposed);
        Assert.Same(fallbackWaveOut, result.OutputDevice);
        Assert.Equal(AudioOutputBackend.WaveOutEvent, result.Backend);
        Assert.True(result.IsFallback);
        Assert.Contains("Simulated Init failure", result.FallbackReason, StringComparison.Ordinal);
        Assert.True(fallbackWaveOut.InitCalled);
        Assert.Equal(100, fallbackLatency);
    }

    /// <summary>
    /// WASAPI 生成自体が例外をスローしフォールバック先も失敗した場合、フォールバックデバイスが破棄され例外が伝播することを検証します。
    /// </summary>
    [Fact]
    public void CreateAndInitOutputDevice_WASAPIとフォールバック両方失敗時_リソース破棄され例外が送出されること()
    {
        // Arrange
        using var failingWaveOut = new FakeWavePlayer(throwOnInit: true);
        var sut = new AudioOutputFactory(
            _ => throw new InvalidOperationException("WASAPI unavailable"),
            _ => failingWaveOut);

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => sut.CreateAndInitOutputDevice(new DummySampleProvider(), 100));
        Assert.True(failingWaveOut.Disposed);
    }

    /// <summary>
    /// AudioService 再生中にデバイス切断等の例外付き PlaybackStopped が発火してもデッドロックせず非同期クリーンアップされ、再再生できることを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_PlaybackStopped例外発火時_非同期クリーンアップされ再再生可能になること()
    {
        // Arrange
        FakeWavePlayer? firstPlayer = null;
        FakeWavePlayer? secondPlayer = null;
        int createCount = 0;

        var factory = new AudioOutputFactory(
            _ =>
            {
                int count = Interlocked.Increment(ref createCount);
                var player = new FakeWavePlayer();
                if (count == 1)
                {
                    firstPlayer = player;
                }
                else
                {
                    secondPlayer = player;
                }

                return player;
            },
            _ => new FakeWavePlayer());

        var track = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(_tempWavPath!),
            title: "Device Disconnect Test",
            artist: "Test Artist",
            album: "Test Album",
            duration: TimeSpan.FromSeconds(0.5),
            year: 2026,
            trackNumber: 1,
            bitrate: 1411,
            sampleRate: 44100,
            bitsPerSample: 16,
            format: "WAV",
            genre: "Test");

        using var sut = new AudioService(ImmediateUiDispatcher.Instance, settingsService: null, outputFactory: factory);
        bool firstStarted = await sut.PlayTrackAsync(track);
        Assert.True(firstStarted);
        Assert.NotNull(firstPlayer);

        // Act: デバイス抜去による例外停止をシミュレート
        firstPlayer!.RaisePlaybackStopped(new InvalidOperationException("Device disconnected"));

        // 非同期クリーンアップで firstPlayer が破棄されることを待機
        int waitGuard = 0;
        while (!firstPlayer.Disposed && waitGuard++ < 100)
        {
            await Task.Delay(20);
        }

        Assert.True(firstPlayer.Disposed);
        Assert.False(sut.IsPlaying);

        // Assert: 次回再生で新しい出力デバイスが生成され正常に再生再開できる
        bool secondStarted = await sut.PlayTrackAsync(track);
        Assert.True(secondStarted);
        Assert.NotNull(secondPlayer);
        Assert.True(sut.IsPlaying);
    }

    /// <summary>
    /// AudioService で曲切替後に旧デバイスから遅延して PlaybackStopped が発火しても、現在の再生状態やイベントが誤遷移しないことを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_旧デバイスの遅延PlaybackStopped発火時_現在の再生状態とイベントを誤遷移させないこと()
    {
        // Arrange
        FakeWavePlayer? firstPlayer = null;
        int createCount = 0;
        var factory = new AudioOutputFactory(
            _ =>
            {
                var player = new FakeWavePlayer();
                if (Interlocked.Increment(ref createCount) == 1)
                {
                    firstPlayer = player;
                }

                return player;
            },
            _ => new FakeWavePlayer());

        var track = CreateTestTrack("Stale Device Event Test");
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, settingsService: null, outputFactory: factory);

        Assert.True(await sut.PlayTrackAsync(track));
        Assert.NotNull(firstPlayer);

        // 2 回目の再生で新しい出力デバイスへ切り替え
        Assert.True(await sut.PlayTrackAsync(track));

        int stoppedEventCount = 0;
        int stateFalseCount = 0;
        sut.PlaybackStopped += () => Interlocked.Increment(ref stoppedEventCount);
        sut.PlaybackStateChanged += playing =>
        {
            if (!playing)
            {
                Interlocked.Increment(ref stateFalseCount);
            }
        };

        // Act: 旧デバイスから遅延して PlaybackStopped（例外あり）が発火
        firstPlayer!.RaisePlaybackStopped(new InvalidOperationException("Stale device error"));
        await Task.Delay(50);

        // Assert: 現在の再生中状態は維持され、停止通知も誤発火しない
        Assert.True(sut.IsPlaying);
        Assert.Equal(0, stoppedEventCount);
        Assert.Equal(0, stateFalseCount);
    }

    /// <summary>
    /// AudioService.UpdateAudioProperties 経由で境界外のバッファサイズを指定した場合でも、正規化済みレイテンシがファクトリへ渡されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(0, AudioOutputFactory.DefaultOutputLatencyMs)]
    [InlineData(-50, AudioOutputFactory.DefaultOutputLatencyMs)]
    [InlineData(10, AudioOutputFactory.MinOutputLatencyMs)]
    [InlineData(9999, AudioOutputFactory.MaxOutputLatencyMs)]
    public async Task AudioService_UpdateAudioProperties境界外値指定時_正規化済みレイテンシが出力ファクトリへ渡されること(int requestedMs, int expectedMs)
    {
        // Arrange
        int capturedLatency = -1;
        var factory = new AudioOutputFactory(
            latency =>
            {
                capturedLatency = latency;
                return new FakeWavePlayer();
            },
            _ => new FakeWavePlayer());

        var track = CreateTestTrack("Latency Clamp Integration Test");
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, settingsService: null, outputFactory: factory);
        sut.UpdateAudioProperties(44100, requestedMs);

        // Act
        bool started = await sut.PlayTrackAsync(track);

        // Assert
        Assert.True(started);
        Assert.Equal(expectedMs, capturedLatency);
    }

    /// <summary>
    /// NAudioPlaybackEngine で異常停止した出力デバイスが Stop/Dispose 時に例外をスローしても、後続リソース解放が完走し安全に Stopped 状態へ遷移することを検証します。
    /// </summary>
    [Fact]
    public async Task NAudioPlaybackEngine_異常停止デバイスのStopとDisposeが例外を投げても安全にクリーンアップされること()
    {
        // Arrange
        FakeWavePlayer? failingPlayer = null;
        var factory = new AudioOutputFactory(
            _ =>
            {
                failingPlayer = new FakeWavePlayer(throwOnStopOrDispose: true);
                return failingPlayer;
            },
            _ => new FakeWavePlayer());

        var track = CreateTestTrack("Engine Cleanup Exception Resilience Test");
        using var sut = new NAudioPlaybackEngine(factory);
        await sut.LoadTrackAsync(track);
        await sut.PlayAsync();
        Assert.NotNull(failingPlayer);
        Assert.Equal(AudioEffector.Domain.Enums.PlaybackState.Playing, sut.CurrentState);

        // Act: デバイス切断例外を発火させ、非同期クリーンアップ完走（TotalDuration のリセット）を待機
        failingPlayer!.RaisePlaybackStopped(new InvalidOperationException("Device removed"));

        int guard = 0;
        while ((sut.TotalDuration != TimeSpan.Zero || !failingPlayer.Disposed) && guard++ < 100)
        {
            await Task.Delay(20);
        }

        // Assert: 例外で中断せず Stopped 状態・Dispose・リソースクリアが完了している
        Assert.True(failingPlayer.Disposed);
        Assert.Equal(AudioEffector.Domain.Enums.PlaybackState.Stopped, sut.CurrentState);
        Assert.Equal(TimeSpan.Zero, sut.TotalDuration);
    }

    private Track CreateTestTrack(string title)
    {
        return new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(_tempWavPath!),
            title: title,
            artist: "Test Artist",
            album: "Test Album",
            duration: TimeSpan.FromSeconds(0.5),
            year: 2026,
            trackNumber: 1,
            bitrate: 1411,
            sampleRate: 44100,
            bitsPerSample: 16,
            format: "WAV",
            genre: "Test");
    }
}
