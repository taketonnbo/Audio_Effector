using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Audio;
using Moq;
using NAudio.Wave;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Audio;

/// <summary>
/// AudioOutputFactory の WASAPI 優先初期化・WaveOutEvent 自動フォールバック・レイテンシ境界正規化および
/// AudioService での出力デバイス異常停止時の非同期クリーンアップを検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class AudioOutputFactoryTests : IDisposable
{
    private readonly string? _tempWavPath;
    private readonly List<string> _tempAdditionalFiles = new();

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

        foreach (string tempFile in _tempAdditionalFiles)
        {
            if (File.Exists(tempFile))
            {
                try
                {
                    File.Delete(tempFile);
                }
                catch (IOException)
                {
                }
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
        private readonly bool _raisePlaybackStoppedOnStop;
        private readonly Func<IWaveProvider, Exception?>? _initValidator;
        private readonly Action? _onStopCallback;
        private volatile bool _disposed;
        private int _playCallCount;
        private int _pauseCallCount;
        private int _stopCallCount;

        public FakeWavePlayer(
            bool throwOnInit = false,
            bool throwOnStopOrDispose = false,
            Func<IWaveProvider, Exception?>? initValidator = null,
            bool raisePlaybackStoppedOnStop = false,
            Action? onStopCallback = null)
        {
            _throwOnInit = throwOnInit;
            _throwOnStopOrDispose = throwOnStopOrDispose;
            _initValidator = initValidator;
            _raisePlaybackStoppedOnStop = raisePlaybackStoppedOnStop;
            _onStopCallback = onStopCallback;
        }

        public float Volume { get; set; } = 1.0f;

        public NAudio.Wave.PlaybackState PlaybackState { get; private set; } = NAudio.Wave.PlaybackState.Stopped;

        public WaveFormat OutputWaveFormat { get; private set; } = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

        public WaveFormat? InitializedWaveFormat { get; private set; }

        public bool InitCalled { get; private set; }

        public int PlayCallCount => Volatile.Read(ref _playCallCount);

        public int PauseCallCount => Volatile.Read(ref _pauseCallCount);

        public int StopCallCount => Volatile.Read(ref _stopCallCount);

        public bool Disposed => _disposed;

        public event EventHandler<StoppedEventArgs>? PlaybackStopped;

        public void Init(IWaveProvider waveProvider)
        {
            InitCalled = true;
            InitializedWaveFormat = waveProvider.WaveFormat;
            OutputWaveFormat = waveProvider.WaveFormat;

            if (_initValidator != null)
            {
                Exception? validationException = _initValidator(waveProvider);
                if (validationException != null)
                {
                    throw validationException;
                }
            }

            if (_throwOnInit)
            {
                throw new InvalidOperationException("Simulated Init failure");
            }
        }

        public void Play()
        {
            Interlocked.Increment(ref _playCallCount);
            PlaybackState = NAudio.Wave.PlaybackState.Playing;
        }

        public void Pause()
        {
            Interlocked.Increment(ref _pauseCallCount);
            PlaybackState = NAudio.Wave.PlaybackState.Paused;
        }

        public void Stop()
        {
            bool wasActive = PlaybackState != NAudio.Wave.PlaybackState.Stopped;
            Interlocked.Increment(ref _stopCallCount);
            PlaybackState = NAudio.Wave.PlaybackState.Stopped;
            _onStopCallback?.Invoke();
            if (_throwOnStopOrDispose)
            {
                throw new InvalidOperationException("Simulated Stop failure");
            }

            if (wasActive && _raisePlaybackStoppedOnStop)
            {
                PlaybackStopped?.Invoke(this, new StoppedEventArgs());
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

        using var sut = new AudioService(ImmediateUiDispatcher.Instance, settingsService: CreateDefaultSettingsService(), outputFactory: factory);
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
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, settingsService: CreateDefaultSettingsService(), outputFactory: factory);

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
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, settingsService: CreateDefaultSettingsService(), outputFactory: factory);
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

    /// <summary>
    /// WASAPI 排他モードで 32-bit float が NotSupportedException になる環境でも、デバイスが受け付ける整数 PCM（32-bit / 24-bit in 32-bit / 24-bit / 16-bit）へ変換して排他初期化に成功することを検証します。
    /// </summary>
    [Theory]
    [InlineData(32, 32, false)]
    [InlineData(32, 24, true)]
    [InlineData(24, 24, false)]
    [InlineData(16, 16, false)]
    public void CreateAndInitOutputDevice_WASAPI排他でFloat非対応かつ整数PCM対応デバイス時_整数PCM変換で排他初期化に成功すること(
        int acceptedContainerBits,
        int acceptedValidBits,
        bool requireExtensible)
    {
        // Arrange
        var createdExclusivePlayers = new List<FakeWavePlayer>();
        bool sharedCalled = false;
        var sut = new AudioOutputFactory(
            wasapiSharedCreator: _ =>
            {
                sharedCalled = true;
                return new FakeWavePlayer();
            },
            wasapiExclusiveCreator: _ =>
            {
                var player = new FakeWavePlayer(initValidator: provider =>
                {
                    WaveFormat wf = provider.WaveFormat;
                    if (wf.Encoding == WaveFormatEncoding.IeeeFloat)
                    {
                        return new NotSupportedException("Can't find a supported format to use");
                    }

                    bool isExtensible = wf is PcmWaveFormatExtensible;
                    int validBits = wf is PcmWaveFormatExtensible ext ? ext.ValidBitsPerSample : wf.BitsPerSample;
                    bool matches = wf.BitsPerSample == acceptedContainerBits
                        && validBits == acceptedValidBits
                        && isExtensible == requireExtensible;

                    return matches ? null : new NotSupportedException($"Unsupported format: {wf}");
                });
                createdExclusivePlayers.Add(player);
                return player;
            },
            waveOutCreator: _ => new FakeWavePlayer());

        // Act
        AudioOutputCreationResult result = sut.CreateAndInitOutputDevice(
            new DummySampleProvider(),
            latencyMs: 100,
            outputMode: AudioOutputMode.WasapiExclusive);

        // Assert
        Assert.Equal(AudioOutputBackend.WasapiExclusiveEventSync, result.Backend);
        Assert.False(result.IsFallback);
        Assert.Null(result.FallbackReason);
        Assert.False(sharedCalled);

        var wrappedPlayer = Assert.IsType<WasapiExclusiveWavePlayer>(result.OutputDevice);
        var activePlayer = Assert.IsType<FakeWavePlayer>(wrappedPlayer.InnerPlayer);
        Assert.False(activePlayer.Disposed);
        Assert.NotNull(activePlayer.InitializedWaveFormat);
        Assert.Equal(acceptedContainerBits, activePlayer.InitializedWaveFormat!.BitsPerSample);
        Assert.Equal(requireExtensible, activePlayer.InitializedWaveFormat is PcmWaveFormatExtensible);

        // 成功前に失敗した試行デバイスはすべて破棄されていること
        foreach (FakeWavePlayer player in createdExclusivePlayers)
        {
            if (!ReferenceEquals(player, activePlayer))
            {
                Assert.True(player.Disposed);
            }
        }

        result.OutputDevice.Dispose();
    }

    /// <summary>
    /// WASAPI 排他モードで全候補フォーマットの初期化に失敗した場合のみ WASAPI 共有モードへフォールバックし、元の 32-bit float で初期化されることを検証します。
    /// </summary>
    [Fact]
    public void CreateAndInitOutputDevice_WASAPI排他で全候補フォーマット失敗時_WASAPI共有モードへフォールバックすること()
    {
        // Arrange
        var exclusivePlayers = new List<FakeWavePlayer>();
        using var sharedPlayer = new FakeWavePlayer();
        var sut = new AudioOutputFactory(
            wasapiSharedCreator: _ => sharedPlayer,
            wasapiExclusiveCreator: _ =>
            {
                var player = new FakeWavePlayer(initValidator: _ => new NotSupportedException("Can't find a supported format to use"));
                exclusivePlayers.Add(player);
                return player;
            },
            waveOutCreator: _ => new FakeWavePlayer());

        // Act
        AudioOutputCreationResult result = sut.CreateAndInitOutputDevice(
            new DummySampleProvider(),
            latencyMs: 200,
            outputMode: AudioOutputMode.WasapiExclusive);

        // Assert
        Assert.Equal(AudioOutputBackend.WasapiSharedEventSync, result.Backend);
        Assert.True(result.IsFallback);
        Assert.NotNull(result.FallbackReason);
        Assert.Contains("32-bit PCM", result.FallbackReason, StringComparison.Ordinal);
        Assert.Contains("16-bit PCM", result.FallbackReason, StringComparison.Ordinal);
        Assert.Same(sharedPlayer, result.OutputDevice);
        Assert.Equal(WaveFormatEncoding.IeeeFloat, sharedPlayer.InitializedWaveFormat?.Encoding);
        Assert.Equal(8, exclusivePlayers.Count);
        Assert.All(exclusivePlayers, player => Assert.True(player.Disposed));
    }

    /// <summary>
    /// 事前照会で特定フォーマットのみ対応と判定された場合、そのフォーマットのみが WASAPI 排他初期化に渡されることを検証します。
    /// </summary>
    [Fact]
    public void CreateAndInitOutputDevice_事前照会で32bit整数PCMのみ対応時_対象フォーマットのみ試行して成功すること()
    {
        // Arrange
        int exclusiveCreateCount = 0;
        FakeWavePlayer? createdPlayer = null;
        var sut = new AudioOutputFactory(
            wasapiSharedCreator: _ => new FakeWavePlayer(),
            wasapiExclusiveCreator: _ =>
            {
                exclusiveCreateCount++;
                createdPlayer = new FakeWavePlayer();
                return createdPlayer;
            },
            waveOutCreator: _ => new FakeWavePlayer(),
            exclusiveFormatSupportChecker: wf => wf.Encoding == WaveFormatEncoding.Pcm && wf.BitsPerSample == 32);

        // Act
        AudioOutputCreationResult result = sut.CreateAndInitOutputDevice(
            new DummySampleProvider(),
            latencyMs: 100,
            outputMode: AudioOutputMode.WasapiExclusive);

        // Assert
        Assert.Equal(AudioOutputBackend.WasapiExclusiveEventSync, result.Backend);
        Assert.False(result.IsFallback);
        Assert.Equal(1, exclusiveCreateCount);
        Assert.NotNull(createdPlayer);
        Assert.Equal(WaveFormatEncoding.Pcm, createdPlayer!.InitializedWaveFormat?.Encoding);
        Assert.Equal(32, createdPlayer.InitializedWaveFormat?.BitsPerSample);
        result.OutputDevice.Dispose();
    }

    /// <summary>
    /// 事前照会で全フォーマット非対応と判定された場合（Bluetooth や非対応サンプルレート等）、排他デバイスを生成せず共有モードへ安全にフォールバックすることを検証します。
    /// </summary>
    [Fact]
    public void CreateAndInitOutputDevice_事前照会で全候補非対応時_排他生成を省略して共有モードへフォールバックすること()
    {
        // Arrange
        int exclusiveCreateCount = 0;
        using var sharedPlayer = new FakeWavePlayer();
        var sut = new AudioOutputFactory(
            wasapiSharedCreator: _ => sharedPlayer,
            wasapiExclusiveCreator: _ =>
            {
                exclusiveCreateCount++;
                return new FakeWavePlayer();
            },
            waveOutCreator: _ => new FakeWavePlayer(),
            exclusiveFormatSupportChecker: _ => false);

        // Act
        AudioOutputCreationResult result = sut.CreateAndInitOutputDevice(
            new DummySampleProvider(),
            latencyMs: 100,
            outputMode: AudioOutputMode.WasapiExclusive);

        // Assert
        Assert.Equal(0, exclusiveCreateCount);
        Assert.Equal(AudioOutputBackend.WasapiSharedEventSync, result.Backend);
        Assert.True(result.IsFallback);
        Assert.NotNull(result.FallbackReason);
        Assert.Contains("対応フォーマットなし", result.FallbackReason, StringComparison.Ordinal);
        Assert.Same(sharedPlayer, result.OutputDevice);
    }

    /// <summary>
    /// 他プロセス占有（AUDCLNT_E_DEVICE_IN_USE）や排他禁止（AUDCLNT_E_EXCLUSIVE_MODE_NOT_ALLOWED）の COMException 発生時は、残りの候補を試行せず即座に共有モードへフォールバックすることを検証します。
    /// </summary>
    [Theory]
    [InlineData(unchecked((int)0x8889000A))]
    [InlineData(unchecked((int)0x8889000E))]
    public void CreateAndInitOutputDevice_排他不可COMException発生時_後続候補を打ち切って共有モードへフォールバックすること(int hresult)
    {
        // Arrange
        int exclusiveCreateCount = 0;
        using var sharedPlayer = new FakeWavePlayer();
        var sut = new AudioOutputFactory(
            wasapiSharedCreator: _ => sharedPlayer,
            wasapiExclusiveCreator: _ =>
            {
                exclusiveCreateCount++;
                return new FakeWavePlayer(initValidator: _ => Marshal.GetExceptionForHR(hresult));
            },
            waveOutCreator: _ => new FakeWavePlayer());

        // Act
        AudioOutputCreationResult result = sut.CreateAndInitOutputDevice(
            new DummySampleProvider(),
            latencyMs: 100,
            outputMode: AudioOutputMode.WasapiExclusive);

        // Assert
        Assert.Equal(1, exclusiveCreateCount);
        Assert.Equal(AudioOutputBackend.WasapiSharedEventSync, result.Backend);
        Assert.True(result.IsFallback);
        Assert.Same(sharedPlayer, result.OutputDevice);
    }

    /// <summary>
    /// CreateAndInitWaveProviderOutputDevice（DoP 経路）で allowFallback=false 指定時、従来通り IWaveProvider をそのまま渡し失敗時に例外を送出することを検証します。
    /// </summary>
    [Fact]
    public void CreateAndInitWaveProviderOutputDevice_DoP相当のallowFallbackFalse失敗時_フォールバックせず例外を送出すること()
    {
        // Arrange
        bool sharedCalled = false;
        using var failingExclusive = new FakeWavePlayer(throwOnInit: true);
        var sut = new AudioOutputFactory(
            wasapiSharedCreator: _ =>
            {
                sharedCalled = true;
                return new FakeWavePlayer();
            },
            wasapiExclusiveCreator: _ => failingExclusive,
            waveOutCreator: _ => new FakeWavePlayer());
        var waveProvider = new SampleToPcmWaveProvider(new DummySampleProvider(), PcmOutputFormat.Pcm24);

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => sut.CreateAndInitWaveProviderOutputDevice(
            waveProvider,
            latencyMs: 100,
            outputMode: AudioOutputMode.WasapiExclusive,
            allowFallback: false));
        Assert.True(failingExclusive.Disposed);
        Assert.False(sharedCalled);
    }

    /// <summary>
    /// 整数 PCM 全候補が非対応でも 32-bit IEEE Float に対応している排他デバイスであれば、最終候補で排他初期化に成功することを検証します。
    /// </summary>
    [Fact]
    public void CreateAndInitOutputDevice_WASAPI排他で32bitFloatのみ対応時_最終候補で排他初期化に成功すること()
    {
        // Arrange
        var createdExclusivePlayers = new List<FakeWavePlayer>();
        var sut = new AudioOutputFactory(
            wasapiSharedCreator: _ => new FakeWavePlayer(),
            wasapiExclusiveCreator: _ =>
            {
                var player = new FakeWavePlayer(initValidator: provider =>
                    provider.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat
                        ? null
                        : new NotSupportedException("Only 32-bit float is supported"));
                createdExclusivePlayers.Add(player);
                return player;
            },
            waveOutCreator: _ => new FakeWavePlayer());

        // Act
        AudioOutputCreationResult result = sut.CreateAndInitOutputDevice(
            new DummySampleProvider(),
            latencyMs: 100,
            outputMode: AudioOutputMode.WasapiExclusive);

        // Assert
        Assert.Equal(AudioOutputBackend.WasapiExclusiveEventSync, result.Backend);
        Assert.False(result.IsFallback);
        Assert.Equal(8, createdExclusivePlayers.Count);
        var wrappedPlayer = Assert.IsType<WasapiExclusiveWavePlayer>(result.OutputDevice);
        var activePlayer = Assert.IsType<FakeWavePlayer>(wrappedPlayer.InnerPlayer);
        Assert.Equal(WaveFormatEncoding.IeeeFloat, activePlayer.InitializedWaveFormat?.Encoding);
        for (int i = 0; i < createdExclusivePlayers.Count - 1; i++)
        {
            Assert.True(createdExclusivePlayers[i].Disposed);
        }

        result.OutputDevice.Dispose();
    }

    /// <summary>
    /// 事前照会デリゲートが例外をスローした場合でも直接試行へフォールバックし、対応整数 PCM で排他初期化に成功することを検証します。
    /// </summary>
    [Fact]
    public void CreateAndInitOutputDevice_事前照会が例外送出時_直接試行へ移行して排他初期化に成功すること()
    {
        // Arrange
        var sut = new AudioOutputFactory(
            wasapiSharedCreator: _ => new FakeWavePlayer(),
            wasapiExclusiveCreator: _ => new FakeWavePlayer(initValidator: provider =>
                provider.WaveFormat.Encoding == WaveFormatEncoding.Pcm && provider.WaveFormat.BitsPerSample == 16
                    ? null
                    : new NotSupportedException("Only 16-bit PCM is supported")),
            waveOutCreator: _ => new FakeWavePlayer(),
            exclusiveFormatSupportChecker: _ => throw new InvalidOperationException("Simulated probe failure"));

        // Act
        AudioOutputCreationResult result = sut.CreateAndInitOutputDevice(
            new DummySampleProvider(),
            latencyMs: 100,
            outputMode: AudioOutputMode.WasapiExclusive);

        // Assert
        Assert.Equal(AudioOutputBackend.WasapiExclusiveEventSync, result.Backend);
        Assert.False(result.IsFallback);
        var wrappedPlayer = Assert.IsType<WasapiExclusiveWavePlayer>(result.OutputDevice);
        var activePlayer = Assert.IsType<FakeWavePlayer>(wrappedPlayer.InnerPlayer);
        Assert.Equal(16, activePlayer.InitializedWaveFormat?.BitsPerSample);
        result.OutputDevice.Dispose();
    }

    /// <summary>
    /// AudioService で WASAPI 排他モード設定時に 32-bit float 非対応・整数 PCM 対応デバイスへ再生すると、WASAPI Exclusive かつビットパーフェクトとして反映されることを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_WASAPI排他モードでFloat非対応かつ整数PCM対応デバイス再生時_排他出力とシグナルパスが正しく反映されること()
    {
        // Arrange
        var factory = new AudioOutputFactory(
            wasapiSharedCreator: _ => new FakeWavePlayer(),
            wasapiExclusiveCreator: _ => new FakeWavePlayer(initValidator: provider =>
                provider.WaveFormat.Encoding == WaveFormatEncoding.Pcm && provider.WaveFormat.BitsPerSample == 24
                    ? null
                    : new NotSupportedException("Only 24-bit integer PCM is supported in exclusive mode")),
            waveOutCreator: _ => new FakeWavePlayer());

        var track = CreateTestTrack("WASAPI Exclusive PCM Playback Test");
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, settingsService: CreateDefaultSettingsService(), outputFactory: factory);
        sut.UpdateAudioOutputSettings(
            AudioOutputMode.WasapiExclusive,
            followSourceSampleRate: true,
            DsdOutputMode.PcmConversion);
        sut.SetEqualizerEnabled(false);

        // Act
        bool started = await sut.PlayTrackAsync(track);
        AudioSignalPathInfo signalPath = sut.GetCurrentSignalPathInfo();

        // Assert
        Assert.True(started);
        Assert.Equal("WASAPI 排他モード", sut.ActiveOutputStatusText);
        Assert.Equal("WASAPI Exclusive", signalPath.OutputModeLabel);
        Assert.True(signalPath.IsBitExact);
    }

    /// <summary>
    /// CreateAndInitWaveProviderOutputDevice（DoP 排他経路）成功時に WasapiExclusiveWavePlayer でラップされ、共有モード・WaveOut には影響しないことを検証します。
    /// </summary>
    [Fact]
    public void CreateAndInitWaveProviderOutputDevice_WASAPI排他成功時_WasapiExclusiveWavePlayerでラップされて返ること()
    {
        // Arrange
        using var innerExclusive = new FakeWavePlayer(raisePlaybackStoppedOnStop: true);
        using var innerShared = new FakeWavePlayer();
        using var innerWaveOut = new FakeWavePlayer();
        var sut = new AudioOutputFactory(
            wasapiSharedCreator: _ => innerShared,
            wasapiExclusiveCreator: _ => innerExclusive,
            waveOutCreator: _ => innerWaveOut);
        var waveProvider = new SampleToPcmWaveProvider(new DummySampleProvider(), PcmOutputFormat.Pcm24);

        // Act
        AudioOutputCreationResult exclusiveResult = sut.CreateAndInitWaveProviderOutputDevice(
            waveProvider,
            latencyMs: 100,
            outputMode: AudioOutputMode.WasapiExclusive,
            allowFallback: false);
        AudioOutputCreationResult sharedResult = sut.CreateAndInitWaveProviderOutputDevice(
            waveProvider,
            latencyMs: 100,
            outputMode: AudioOutputMode.WasapiShared);
        AudioOutputCreationResult waveOutResult = sut.CreateAndInitWaveProviderOutputDevice(
            waveProvider,
            latencyMs: 100,
            outputMode: AudioOutputMode.WaveOut);

        // Assert
        var wrappedExclusive = Assert.IsType<WasapiExclusiveWavePlayer>(exclusiveResult.OutputDevice);
        Assert.Same(innerExclusive, wrappedExclusive.InnerPlayer);
        Assert.Same(innerShared, sharedResult.OutputDevice);
        Assert.Same(innerWaveOut, waveOutResult.OutputDevice);

        wrappedExclusive.Dispose();
    }

    /// <summary>
    /// AudioService の WASAPI 排他再生で Pause と ResumeAsync を実行したとき、内部デバイスが Stop されて DMA ループを防ぎつつ、停止誤遷移せず一時停止維持および再開できることを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_WASAPI排他モードでPauseとResumeAsync実行時_停止誤遷移せず一時停止と再開ができること()
    {
        // Arrange
        FakeWavePlayer? innerExclusivePlayer = null;
        var factory = new AudioOutputFactory(
            wasapiSharedCreator: _ => new FakeWavePlayer(),
            wasapiExclusiveCreator: _ =>
            {
                innerExclusivePlayer = new FakeWavePlayer(raisePlaybackStoppedOnStop: true);
                return innerExclusivePlayer;
            },
            waveOutCreator: _ => new FakeWavePlayer());

        var track = CreateTestTrack("WASAPI Exclusive Pause Resume Test");
        using var sut = new AudioService(
            ImmediateUiDispatcher.Instance,
            settingsService: CreateDefaultSettingsService(),
            outputFactory: factory);
        sut.UpdateAudioOutputSettings(
            AudioOutputMode.WasapiExclusive,
            followSourceSampleRate: true,
            DsdOutputMode.PcmConversion);

        int stoppedEventCount = 0;
        var stateChanges = new List<bool>();
        sut.PlaybackStopped += () => Interlocked.Increment(ref stoppedEventCount);
        sut.PlaybackStateChanged += isPlaying => stateChanges.Add(isPlaying);

        Assert.True(await sut.PlayTrackAsync(track));
        Assert.NotNull(innerExclusivePlayer);
        Assert.True(sut.IsPlaying);
        Assert.False(sut.IsPaused);

        // Act: 一時停止
        bool paused = sut.Pause();

        // Assert: 内部 Stop が呼ばれつつ、停止イベントは誤発火せず Paused 状態を維持する
        Assert.True(paused);
        Assert.False(sut.IsPlaying);
        Assert.True(sut.IsPaused);
        Assert.Equal(0, stoppedEventCount);
        Assert.Equal(1, innerExclusivePlayer!.StopCallCount);
        Assert.Equal(0, innerExclusivePlayer.PauseCallCount);
        Assert.Equal(NAudio.Wave.PlaybackState.Stopped, innerExclusivePlayer.PlaybackState);

        // Act: 再開
        bool resumed = await sut.ResumeAsync();

        // Assert: 同一デバイスで内部 Play が再呼び出しされ Playing に復帰する
        Assert.True(resumed);
        Assert.True(sut.IsPlaying);
        Assert.False(sut.IsPaused);
        Assert.Equal(0, stoppedEventCount);
        Assert.Equal(2, innerExclusivePlayer.PlayCallCount);
        Assert.False(innerExclusivePlayer.Disposed);
        Assert.Contains(false, stateChanges);
        Assert.True(stateChanges[^1]);
    }

    /// <summary>
    /// AudioService の WASAPI 排他再生で PauseForSeek と ResumeAfterSeek を実行したとき、シーク中の一時停止で停止誤遷移せずシーク位置から再開できることを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_WASAPI排他モードでPauseForSeekとResumeAfterSeek実行時_停止誤遷移せず再開できること()
    {
        // Arrange
        FakeWavePlayer? innerExclusivePlayer = null;
        var factory = new AudioOutputFactory(
            wasapiSharedCreator: _ => new FakeWavePlayer(),
            wasapiExclusiveCreator: _ =>
            {
                innerExclusivePlayer = new FakeWavePlayer(raisePlaybackStoppedOnStop: true);
                return innerExclusivePlayer;
            },
            waveOutCreator: _ => new FakeWavePlayer());

        var track = CreateTestTrack("WASAPI Exclusive Seek Pause Test");
        using var sut = new AudioService(
            ImmediateUiDispatcher.Instance,
            settingsService: CreateDefaultSettingsService(),
            outputFactory: factory);
        sut.UpdateAudioOutputSettings(
            AudioOutputMode.WasapiExclusive,
            followSourceSampleRate: true,
            DsdOutputMode.PcmConversion);

        int stoppedEventCount = 0;
        sut.PlaybackStopped += () => Interlocked.Increment(ref stoppedEventCount);

        Assert.True(await sut.PlayTrackAsync(track));
        Assert.NotNull(innerExclusivePlayer);

        // Act: シーク開始一時停止 → シーク → シーク終了再開
        sut.PauseForSeek();

        // Assert: シークドラッグ中は内部 Stop されつつ論理 Paused を維持し、PlaybackStopped を誤発火しない
        Assert.False(sut.IsPlaying);
        Assert.True(sut.IsPaused);
        Assert.Equal(0, stoppedEventCount);
        Assert.Equal(1, innerExclusivePlayer!.StopCallCount);
        Assert.Equal(0, innerExclusivePlayer.PauseCallCount);

        sut.SeekTo(0.4);
        sut.ResumeAfterSeek();

        // Assert: 再開後に Playing へ復帰し、シーク先位置が維持されている
        Assert.True(sut.IsPlaying);
        Assert.False(sut.IsPaused);
        Assert.Equal(0, stoppedEventCount);
        Assert.Equal(2, innerExclusivePlayer.PlayCallCount);
        Assert.True(sut.CurrentTime >= TimeSpan.FromMilliseconds(150));
    }

    /// <summary>
    /// AudioService の WASAPI 排他再生で一時停止中にデバイス抜去等の例外付き PlaybackStopped が発火した場合、非同期クリーンアップされ停止状態へ復帰することを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_WASAPI排他モードの一時停止中に例外停止発火時_非同期クリーンアップされ停止状態へ復帰すること()
    {
        // Arrange
        FakeWavePlayer? innerExclusivePlayer = null;
        var factory = new AudioOutputFactory(
            wasapiSharedCreator: _ => new FakeWavePlayer(),
            wasapiExclusiveCreator: _ =>
            {
                innerExclusivePlayer = new FakeWavePlayer(raisePlaybackStoppedOnStop: true);
                return innerExclusivePlayer;
            },
            waveOutCreator: _ => new FakeWavePlayer());

        var track = CreateTestTrack("WASAPI Exclusive Paused Disconnect Test");
        using var sut = new AudioService(
            ImmediateUiDispatcher.Instance,
            settingsService: CreateDefaultSettingsService(),
            outputFactory: factory);
        sut.UpdateAudioOutputSettings(
            AudioOutputMode.WasapiExclusive,
            followSourceSampleRate: true,
            DsdOutputMode.PcmConversion);

        int stoppedEventCount = 0;
        sut.PlaybackStopped += () => Interlocked.Increment(ref stoppedEventCount);

        Assert.True(await sut.PlayTrackAsync(track));
        Assert.NotNull(innerExclusivePlayer);
        Assert.True(sut.Pause());
        Assert.True(sut.IsPaused);
        Assert.Equal(0, stoppedEventCount);

        // Act: 一時停止中にデバイス切断例外が発生
        innerExclusivePlayer!.RaisePlaybackStopped(new InvalidOperationException("USB-DAC unplugged while paused"));

        int waitGuard = 0;
        while (!innerExclusivePlayer.Disposed && waitGuard++ < 100)
        {
            await Task.Delay(20);
        }

        // Assert
        Assert.True(innerExclusivePlayer.Disposed);
        Assert.False(sut.IsPlaying);
        Assert.False(sut.IsPaused);
        Assert.Equal(1, stoppedEventCount);
    }

    /// <summary>
    /// AudioService.Pause の実行中（AudioService._lock 保持中）に排他出力の内部 Stop 待機スレッドとは別スレッドから例外付き PlaybackStopped が発火しても、
    /// デッドロックせず非同期クリーンアップ・停止状態復帰および単一の停止通知が完了することを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_WASAPI排他モードのPause内部Stop中に別スレッドから例外停止発火時_デッドロックせず停止状態へ復帰すること()
    {
        // Arrange
        FakeWavePlayer? innerExclusivePlayer = null;
        int stopCallbackEntered = 0;
        using var workerCompleted = new ManualResetEventSlim(false);
        var factory = new AudioOutputFactory(
            wasapiSharedCreator: _ => new FakeWavePlayer(),
            wasapiExclusiveCreator: _ =>
            {
                innerExclusivePlayer = new FakeWavePlayer(
                    raisePlaybackStoppedOnStop: false,
                    onStopCallback: () =>
                    {
                        if (Interlocked.Increment(ref stopCallbackEntered) == 1)
                        {
                            // WasapiOut.Stop() が playThread.Join() で待機中に、playThread 側から例外付き PlaybackStopped が発火する状況を再現
                            var worker = Task.Run(() =>
                            {
                                innerExclusivePlayer!.RaisePlaybackStopped(
                                    new InvalidOperationException("USB-DAC removed during pause stop"));
                                workerCompleted.Set();
                            });

                            Assert.True(
                                workerCompleted.Wait(TimeSpan.FromSeconds(5)),
                                "AudioService.Pause 中の別スレッド例外停止処理が AudioService._lock とデッドロックしました。");
                            worker.GetAwaiter().GetResult();
                        }
                    });
                return innerExclusivePlayer;
            },
            waveOutCreator: _ => new FakeWavePlayer());

        var track = CreateTestTrack("WASAPI Exclusive Pause Stop Exception Deadlock Test");
        using var sut = new AudioService(
            ImmediateUiDispatcher.Instance,
            settingsService: CreateDefaultSettingsService(),
            outputFactory: factory);
        sut.UpdateAudioOutputSettings(
            AudioOutputMode.WasapiExclusive,
            followSourceSampleRate: true,
            DsdOutputMode.PcmConversion);

        int stoppedEventCount = 0;
        int stateFalseCount = 0;
        sut.PlaybackStopped += () => Interlocked.Increment(ref stoppedEventCount);
        sut.PlaybackStateChanged += isPlaying =>
        {
            if (!isPlaying)
            {
                Interlocked.Increment(ref stateFalseCount);
            }
        };

        Assert.True(await sut.PlayTrackAsync(track));
        Assert.NotNull(innerExclusivePlayer);

        // Act: AudioService._lock 保持中の Pause() 実行中に playThread 側から例外停止が発火する
        bool pauseResult = sut.Pause();

        int waitGuard = 0;
        while (!innerExclusivePlayer!.Disposed && waitGuard++ < 100)
        {
            await Task.Delay(20);
        }

        // Assert: デッドロックせず、戻り値 false・PlaybackStateChanged(false) 1 回・非同期解放完了で停止状態へ復帰する
        Assert.False(pauseResult);
        Assert.True(innerExclusivePlayer.Disposed);
        Assert.False(sut.IsPlaying);
        Assert.False(sut.IsPaused);
        Assert.Equal(1, stoppedEventCount);
        Assert.Equal(1, stateFalseCount);
    }

    /// <summary>
    /// AudioService.TogglePlayPause を WASAPI 排他モードで連続実行したとき、停止誤遷移せず一時停止と再開を切り替えられることを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_WASAPI排他モードでTogglePlayPause実行時_停止誤遷移せず一時停止と再開を切り替えられること()
    {
        // Arrange
        FakeWavePlayer? innerExclusivePlayer = null;
        var factory = new AudioOutputFactory(
            wasapiSharedCreator: _ => new FakeWavePlayer(),
            wasapiExclusiveCreator: _ =>
            {
                innerExclusivePlayer = new FakeWavePlayer(raisePlaybackStoppedOnStop: true);
                return innerExclusivePlayer;
            },
            waveOutCreator: _ => new FakeWavePlayer());

        var track = CreateTestTrack("WASAPI Exclusive TogglePlayPause Test");
        using var sut = new AudioService(
            ImmediateUiDispatcher.Instance,
            settingsService: CreateDefaultSettingsService(),
            outputFactory: factory);
        sut.UpdateAudioOutputSettings(
            AudioOutputMode.WasapiExclusive,
            followSourceSampleRate: true,
            DsdOutputMode.PcmConversion);

        int stoppedEventCount = 0;
        sut.PlaybackStopped += () => Interlocked.Increment(ref stoppedEventCount);

        Assert.True(await sut.PlayTrackAsync(track));
        Assert.NotNull(innerExclusivePlayer);

        var pausedNotified = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumedNotified = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        sut.PlaybackStateChanged += isPlaying =>
        {
            if (!isPlaying)
            {
                pausedNotified.TrySetResult(false);
            }
            else if (pausedNotified.Task.IsCompleted)
            {
                resumedNotified.TrySetResult(true);
            }
        };

        // Act: 1 回目のトグルで一時停止
        sut.TogglePlayPause();
        bool stateAfterPause = await pausedNotified.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Assert
        Assert.False(stateAfterPause);
        Assert.True(sut.IsPaused);
        Assert.False(sut.IsPlaying);
        Assert.Equal(0, stoppedEventCount);
        Assert.Equal(1, innerExclusivePlayer!.StopCallCount);
        Assert.Equal(0, innerExclusivePlayer.PauseCallCount);

        // Act: 2 回目のトグルで再開
        sut.TogglePlayPause();
        bool stateAfterResume = await resumedNotified.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Assert
        Assert.True(stateAfterResume);
        Assert.True(sut.IsPlaying);
        Assert.False(sut.IsPaused);
        Assert.Equal(0, stoppedEventCount);
        Assert.Equal(2, innerExclusivePlayer.PlayCallCount);
    }

    /// <summary>
    /// 同一デバイス上で同時に 1 つしか WASAPI 排他オープンを許さない（未 Dispose の排他デバイスが残っていると
    /// 排他・共有の双方で COMException 0x8889000A を送出する）単一占有モックファクトリ。
    /// </summary>
    private sealed class SingleOccupancyExclusiveOutputFactory : IAudioOutputFactory
    {
        private const int AudclntEDeviceInUse = unchecked((int)0x8889000A);
        private readonly object _stateLock = new();
        private readonly AudioOutputFactory _inner;
        private readonly List<ExclusiveTrackingWavePlayer> _exclusivePlayers = [];
        private readonly List<AudioOutputCreationResult> _creationResults = [];
        private readonly Action<int>? _onBeforeExclusiveInit;
        private readonly Func<int, bool>? _shouldFailAllBackends;
        private int _exclusiveInitAttemptSequence;
        private int _activeExclusiveCount;
        private int _maxConcurrentExclusiveCount;
        private int _sharedAttemptCount;
        private int _waveOutAttemptCount;
        private int _createCallCount;

        public SingleOccupancyExclusiveOutputFactory(
            Action<int>? onBeforeExclusiveInit = null,
            Func<int, bool>? shouldFailAllBackends = null)
        {
            _onBeforeExclusiveInit = onBeforeExclusiveInit;
            _shouldFailAllBackends = shouldFailAllBackends;
            _inner = new AudioOutputFactory(
                wasapiSharedCreator: _ =>
                {
                    int attempt = Interlocked.Increment(ref _sharedAttemptCount);
                    return new ExclusiveTrackingWavePlayer(
                        isExclusive: false,
                        onInit: () =>
                        {
                            if (_shouldFailAllBackends?.Invoke(Volatile.Read(ref _createCallCount)) == true)
                            {
                                throw new InvalidOperationException($"Simulated shared failure #{attempt}");
                            }

                            lock (_stateLock)
                            {
                                if (_activeExclusiveCount > 0)
                                {
                                    throw Marshal.GetExceptionForHR(AudclntEDeviceInUse)!;
                                }
                            }
                        },
                        onDispose: () => { });
                },
                wasapiExclusiveCreator: _ =>
                {
                    ExclusiveTrackingWavePlayer? created = null;
                    created = new ExclusiveTrackingWavePlayer(
                        isExclusive: true,
                        onInit: () =>
                        {
                            int initSequence = Interlocked.Increment(ref _exclusiveInitAttemptSequence);
                            _onBeforeExclusiveInit?.Invoke(initSequence);

                            if (_shouldFailAllBackends?.Invoke(Volatile.Read(ref _createCallCount)) == true)
                            {
                                throw new InvalidOperationException($"Simulated exclusive failure #{initSequence}");
                            }

                            lock (_stateLock)
                            {
                                if (_activeExclusiveCount > 0)
                                {
                                    throw Marshal.GetExceptionForHR(AudclntEDeviceInUse)!;
                                }

                                _activeExclusiveCount++;
                                if (_activeExclusiveCount > _maxConcurrentExclusiveCount)
                                {
                                    _maxConcurrentExclusiveCount = _activeExclusiveCount;
                                }

                                created!.MarkExclusiveAcquired();
                            }
                        },
                        onDispose: () =>
                        {
                            lock (_stateLock)
                            {
                                if (created!.TryReleaseExclusive())
                                {
                                    _activeExclusiveCount--;
                                }
                            }
                        });

                    lock (_stateLock)
                    {
                        _exclusivePlayers.Add(created);
                    }

                    return created;
                },
                waveOutCreator: _ =>
                {
                    int attempt = Interlocked.Increment(ref _waveOutAttemptCount);
                    return new ExclusiveTrackingWavePlayer(
                        isExclusive: false,
                        onInit: () =>
                        {
                            if (_shouldFailAllBackends?.Invoke(Volatile.Read(ref _createCallCount)) == true)
                            {
                                throw new InvalidOperationException($"Simulated WaveOut failure #{attempt}");
                            }
                        },
                        onDispose: () => { });
                });
        }

        public int ActiveExclusiveCount
        {
            get { lock (_stateLock) { return _activeExclusiveCount; } }
        }

        public int MaxConcurrentExclusiveCount
        {
            get { lock (_stateLock) { return _maxConcurrentExclusiveCount; } }
        }

        public int SharedAttemptCount => Volatile.Read(ref _sharedAttemptCount);

        public int WaveOutAttemptCount => Volatile.Read(ref _waveOutAttemptCount);

        public ExclusiveTrackingWavePlayer[] GetExclusivePlayersSnapshot()
        {
            lock (_stateLock)
            {
                return _exclusivePlayers.ToArray();
            }
        }

        public AudioOutputCreationResult[] GetCreationResultsSnapshot()
        {
            lock (_stateLock)
            {
                return _creationResults.ToArray();
            }
        }

        public AudioOutputCreationResult CreateAndInitOutputDevice(ISampleProvider sourceProvider, int latencyMs)
        {
            return CreateAndInitOutputDevice(sourceProvider, latencyMs, AudioOutputMode.WasapiShared);
        }

        public AudioOutputCreationResult CreateAndInitOutputDevice(
            ISampleProvider sourceProvider,
            int latencyMs,
            AudioOutputMode outputMode)
        {
            Interlocked.Increment(ref _createCallCount);
            AudioOutputCreationResult result = _inner.CreateAndInitOutputDevice(sourceProvider, latencyMs, outputMode);
            lock (_stateLock)
            {
                _creationResults.Add(result);
            }

            return result;
        }

        public AudioOutputCreationResult CreateAndInitWaveProviderOutputDevice(
            IWaveProvider waveProvider,
            int latencyMs,
            AudioOutputMode outputMode,
            bool allowFallback = true)
        {
            Interlocked.Increment(ref _createCallCount);
            AudioOutputCreationResult result = _inner.CreateAndInitWaveProviderOutputDevice(
                waveProvider,
                latencyMs,
                outputMode,
                allowFallback);
            lock (_stateLock)
            {
                _creationResults.Add(result);
            }

            return result;
        }
    }

    private sealed class ExclusiveTrackingWavePlayer : IWavePlayer
    {
        private readonly Action _onInit;
        private readonly Action _onDispose;
        private bool _exclusiveAcquired;
        private volatile bool _stopped;
        private volatile bool _stoppedBeforeDispose;
        private volatile bool _disposed;

        public ExclusiveTrackingWavePlayer(bool isExclusive, Action onInit, Action onDispose)
        {
            IsExclusive = isExclusive;
            _onInit = onInit;
            _onDispose = onDispose;
        }

        public bool IsExclusive { get; }

        public float Volume { get; set; } = 1.0f;

        public NAudio.Wave.PlaybackState PlaybackState { get; private set; } = NAudio.Wave.PlaybackState.Stopped;

        public WaveFormat OutputWaveFormat { get; private set; } = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

        public bool Disposed => _disposed;

        public bool StoppedBeforeDispose => _stoppedBeforeDispose;

        public event EventHandler<StoppedEventArgs>? PlaybackStopped;

        public void MarkExclusiveAcquired()
        {
            _exclusiveAcquired = true;
        }

        public bool TryReleaseExclusive()
        {
            if (!_exclusiveAcquired)
            {
                return false;
            }

            _exclusiveAcquired = false;
            return true;
        }

        public void Init(IWaveProvider waveProvider)
        {
            OutputWaveFormat = waveProvider.WaveFormat;
            _onInit();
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
            _stopped = true;
        }

        public void RaisePlaybackStopped(Exception? exception)
        {
            PlaybackState = NAudio.Wave.PlaybackState.Stopped;
            PlaybackStopped?.Invoke(this, new StoppedEventArgs(exception));
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _stoppedBeforeDispose = _stopped;
                _disposed = true;
                _onDispose();
            }
        }
    }

    /// <summary>
    /// WASAPI 排他再生中から PlayTrackAsync / PlayPlaylistAsync / NextAsync で別曲へ切り替えても自己競合（0x8889000A）を起こさず、
    /// 常に旧排他デバイス解放後に WasapiExclusiveEventSync（IsFallback == false）で切り替わることを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_WASAPI排他再生中からの曲切替時_自己競合せず排他モードのまま切り替わること()
    {
        // Arrange
        var factory = new SingleOccupancyExclusiveOutputFactory();
        var track1 = CreateTestTrack("Exclusive Track 1");
        var track2 = CreateTestTrack("Exclusive Track 2");
        var track3 = CreateTestTrack("Exclusive Track 3");
        var track4 = CreateTestTrack("Exclusive Track 4");

        using var sut = new AudioService(
            ImmediateUiDispatcher.Instance,
            settingsService: CreateDefaultSettingsService(),
            outputFactory: factory);
        sut.UpdateAudioOutputSettings(
            AudioOutputMode.WasapiExclusive,
            followSourceSampleRate: true,
            DsdOutputMode.PcmConversion);

        // Act
        bool started1 = await sut.PlayTrackAsync(track1);
        bool started2 = await sut.PlayTrackAsync(track2);
        Track? started3 = await sut.PlayPlaylistAsync([track3, track4], startTrack: track3, shuffle: false, repeat: false);
        NextTrackResult nextResult = await sut.NextAsync();

        // Assert
        Assert.True(started1);
        Assert.True(started2);
        Assert.NotNull(started3);
        Assert.Equal(NextTrackResult.Started, nextResult);
        Assert.True(sut.IsPlaying);
        Assert.Equal(track4.Title, sut.CurrentTrack?.Title);
        Assert.Equal("WASAPI 排他モード", sut.ActiveOutputStatusText);
        Assert.Equal(0, factory.SharedAttemptCount);
        Assert.Equal(0, factory.WaveOutAttemptCount);
        Assert.Equal(1, factory.MaxConcurrentExclusiveCount);
        Assert.Equal(1, factory.ActiveExclusiveCount);

        AudioOutputCreationResult[] results = factory.GetCreationResultsSnapshot();
        Assert.Equal(4, results.Length);
        Assert.All(results, r =>
        {
            Assert.Equal(AudioOutputBackend.WasapiExclusiveEventSync, r.Backend);
            Assert.False(r.IsFallback);
        });

        ExclusiveTrackingWavePlayer[] players = factory.GetExclusivePlayersSnapshot();
        Assert.Equal(4, players.Length);
        for (int i = 0; i < players.Length - 1; i++)
        {
            Assert.True(players[i].StoppedBeforeDispose);
            Assert.True(players[i].Disposed);
        }

        Assert.False(players[^1].Disposed);
    }

    /// <summary>
    /// WASAPI 排他一時停止中から PlayTrackAsync / PlayPlaylistAsync / NextAsync で別曲へ切り替えても自己競合（0x8889000A）を起こさず、
    /// WasapiExclusiveEventSync（IsFallback == false）で再生開始されることを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_WASAPI排他一時停止中からの曲切替時_自己競合せず排他モードのまま切り替わること()
    {
        // Arrange
        var factory = new SingleOccupancyExclusiveOutputFactory();
        var track1 = CreateTestTrack("Paused Exclusive Track 1");
        var track2 = CreateTestTrack("Paused Exclusive Track 2");
        var track3 = CreateTestTrack("Paused Exclusive Track 3");
        var track4 = CreateTestTrack("Paused Exclusive Track 4");

        using var sut = new AudioService(
            ImmediateUiDispatcher.Instance,
            settingsService: CreateDefaultSettingsService(),
            outputFactory: factory);
        sut.UpdateAudioOutputSettings(
            AudioOutputMode.WasapiExclusive,
            followSourceSampleRate: true,
            DsdOutputMode.PcmConversion);

        // Act
        Assert.True(await sut.PlayTrackAsync(track1));
        Assert.True(sut.Pause());
        Assert.True(sut.IsPaused);

        bool switchedByPlayTrack = await sut.PlayTrackAsync(track2);
        Assert.True(sut.Pause());
        Assert.True(sut.IsPaused);

        Track? switchedByPlaylist = await sut.PlayPlaylistAsync([track3, track4], startTrack: track3, shuffle: false, repeat: false);
        Assert.True(sut.Pause());
        Assert.True(sut.IsPaused);

        NextTrackResult switchedByNext = await sut.NextAsync();

        // Assert
        Assert.True(switchedByPlayTrack);
        Assert.NotNull(switchedByPlaylist);
        Assert.Equal(NextTrackResult.Started, switchedByNext);
        Assert.True(sut.IsPlaying);
        Assert.False(sut.IsPaused);
        Assert.Equal(track4.Title, sut.CurrentTrack?.Title);
        Assert.Equal("WASAPI 排他モード", sut.ActiveOutputStatusText);
        Assert.Equal(0, factory.SharedAttemptCount);
        Assert.Equal(0, factory.WaveOutAttemptCount);
        Assert.Equal(1, factory.MaxConcurrentExclusiveCount);
        Assert.Equal(1, factory.ActiveExclusiveCount);

        AudioOutputCreationResult[] results = factory.GetCreationResultsSnapshot();
        Assert.Equal(4, results.Length);
        Assert.All(results, r =>
        {
            Assert.Equal(AudioOutputBackend.WasapiExclusiveEventSync, r.Backend);
            Assert.False(r.IsFallback);
        });

        ExclusiveTrackingWavePlayer[] players = factory.GetExclusivePlayersSnapshot();
        Assert.Equal(4, players.Length);
        for (int i = 0; i < players.Length - 1; i++)
        {
            Assert.True(players[i].StoppedBeforeDispose);
            Assert.True(players[i].Disposed);
        }

        Assert.False(players[^1].Disposed);
    }

    /// <summary>
    /// WASAPI 排他再生中に連続スキップが競合し、先行切替が新出力デバイス初期化中に後続要求に追い越された場合でも、
    /// 自己競合・リソースリーク・旧デバイス遅延 PlaybackStopped 誤遷移を起こさず最新要求のみ排他確定することを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_WASAPI排他連続スキップ競合時_自己競合やリークなく最新要求のみ排他確定すること()
    {
        // Arrange
        using var secondInitEntered = new ManualResetEventSlim(false);
        using var allowSecondInitToFinish = new ManualResetEventSlim(false);

        var factory = new SingleOccupancyExclusiveOutputFactory(
            onBeforeExclusiveInit: initSequence =>
            {
                if (initSequence == 2)
                {
                    secondInitEntered.Set();
                    Assert.True(allowSecondInitToFinish.Wait(TimeSpan.FromSeconds(5)));
                }
            });

        var track1 = CreateTestTrack("Skip Race Track 1");
        var track2 = CreateTestTrack("Skip Race Track 2");
        var track3 = CreateTestTrack("Skip Race Track 3");

        using var sut = new AudioService(
            ImmediateUiDispatcher.Instance,
            settingsService: CreateDefaultSettingsService(),
            outputFactory: factory);
        sut.UpdateAudioOutputSettings(
            AudioOutputMode.WasapiExclusive,
            followSourceSampleRate: true,
            DsdOutputMode.PcmConversion);

        Assert.True(await sut.PlayTrackAsync(track1));
        ExclusiveTrackingWavePlayer firstPlayer = factory.GetExclusivePlayersSnapshot()[0];

        int staleStoppedEvents = 0;
        int staleStateFalseEvents = 0;

        // Act: 2 曲目の出力初期化中に 3 曲目で追い越し、さらに旧 1 曲目の遅延 PlaybackStopped も発生させる
        Task<bool> playTrack2Task = sut.PlayTrackAsync(track2);
        Assert.True(secondInitEntered.Wait(TimeSpan.FromSeconds(5)));

        // 旧 1 曲目は 2 曲目の Init 前にすでに解放済みであること
        Assert.True(firstPlayer.Disposed);
        Assert.Equal(0, factory.ActiveExclusiveCount);

        sut.PlaybackStopped += () => Interlocked.Increment(ref staleStoppedEvents);
        sut.PlaybackStateChanged += playing =>
        {
            if (!playing)
            {
                Interlocked.Increment(ref staleStateFalseEvents);
            }
        };

        Task<bool> playTrack3Task = sut.PlayTrackAsync(track3);
        firstPlayer.RaisePlaybackStopped(new InvalidOperationException("Delayed stale stop during switch"));
        allowSecondInitToFinish.Set();

        bool started2 = await playTrack2Task;
        bool started3 = await playTrack3Task;

        // 切替確定後にも旧デバイスからの遅延停止を再度シミュレート
        firstPlayer.RaisePlaybackStopped(new InvalidOperationException("Delayed stale stop after switch"));

        // Assert
        Assert.False(started2);
        Assert.True(started3);
        Assert.True(sut.IsPlaying);
        Assert.Equal(track3.Title, sut.CurrentTrack?.Title);
        Assert.Equal("WASAPI 排他モード", sut.ActiveOutputStatusText);
        Assert.Equal(0, factory.SharedAttemptCount);
        Assert.Equal(0, factory.WaveOutAttemptCount);
        Assert.Equal(1, factory.MaxConcurrentExclusiveCount);
        Assert.Equal(1, factory.ActiveExclusiveCount);
        Assert.Equal(0, staleStoppedEvents);
        Assert.Equal(0, staleStateFalseEvents);

        ExclusiveTrackingWavePlayer[] players = factory.GetExclusivePlayersSnapshot();
        Assert.Equal(3, players.Length);
        Assert.True(players[0].Disposed);
        Assert.True(players[1].Disposed);
        Assert.False(players[2].Disposed);
    }

    /// <summary>
    /// WASAPI 排他再生中から別曲へ切り替えた際に新曲の全出力バックエンド初期化が失敗した場合、
    /// 旧・新デバイスのリソースリークを起こさず停止状態へ整合し、直後の正常曲再生が排他モードで成功することを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_WASAPI排他切替で新曲出力初期化失敗時_リークせず停止状態整合し次回排他再生できること()
    {
        // Arrange
        var factory = new SingleOccupancyExclusiveOutputFactory(
            shouldFailAllBackends: createCallCount => createCallCount == 2);

        var track1 = CreateTestTrack("Recovery Track 1");
        var track2 = CreateTestTrack("Failing Output Track 2");
        var track3 = CreateTestTrack("Recovery Track 3");

        using var sut = new AudioService(
            ImmediateUiDispatcher.Instance,
            settingsService: CreateDefaultSettingsService(),
            outputFactory: factory);
        sut.UpdateAudioOutputSettings(
            AudioOutputMode.WasapiExclusive,
            followSourceSampleRate: true,
            DsdOutputMode.PcmConversion);

        Assert.True(await sut.PlayTrackAsync(track1));
        Assert.True(sut.IsPlaying);

        var stateChanges = new List<bool>();
        sut.PlaybackStateChanged += isPlaying => stateChanges.Add(isPlaying);

        // Act 1: 2 曲目の出力デバイス初期化が全バックエンド失敗
        bool started2 = await sut.PlayTrackAsync(track2);

        // Assert 1: リークゼロかつ停止状態へ整合（UI へ false 通知済み）
        Assert.False(started2);
        Assert.False(sut.IsPlaying);
        Assert.False(sut.IsPaused);
        Assert.Equal(0, factory.ActiveExclusiveCount);
        Assert.Contains(false, stateChanges);
        Assert.All(factory.GetExclusivePlayersSnapshot(), p => Assert.True(p.Disposed));

        // Act 2: 直後に 3 曲目を再生すると排他モードで正常に復旧できる
        bool started3 = await sut.PlayTrackAsync(track3);

        // Assert 2
        Assert.True(started3);
        Assert.True(sut.IsPlaying);
        Assert.Equal(track3.Title, sut.CurrentTrack?.Title);
        Assert.Equal("WASAPI 排他モード", sut.ActiveOutputStatusText);
        Assert.Equal(1, factory.ActiveExclusiveCount);
        Assert.Equal(1, factory.MaxConcurrentExclusiveCount);
        AudioOutputCreationResult lastResult = factory.GetCreationResultsSnapshot()[^1];
        Assert.Equal(AudioOutputBackend.WasapiExclusiveEventSync, lastResult.Backend);
        Assert.False(lastResult.IsFallback);
    }

    /// <summary>
    /// WASAPI 排他再生中に破損ファイルを PlayTrackAsync で指定した場合、準備段階で失敗するため旧排他デバイスが先行解放されず再生継続することを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_WASAPI排他再生中に破損ファイル指定時_旧排他デバイスを解放せず再生継続すること()
    {
        // Arrange
        var factory = new SingleOccupancyExclusiveOutputFactory();
        var validTrack = CreateTestTrack("Valid Exclusive Track");
        string corruptPath = Path.Combine(Path.GetTempPath(), $"AudioOutputFactoryCorrupt_{Guid.NewGuid():N}.wav");
        await File.WriteAllBytesAsync(corruptPath, [0x01, 0x02, 0x03, 0x04]);
        try
        {
            var corruptTrack = new Track(
                id: TrackId.New(),
                filePath: AudioPath.Create(corruptPath),
                title: "Corrupt Track",
                artist: "Test Artist",
                album: "Test Album",
                duration: TimeSpan.FromSeconds(0.5),
                year: 2026,
                trackNumber: 2,
                bitrate: 1411,
                sampleRate: 44100,
                bitsPerSample: 16,
                format: "WAV",
                genre: "Test");

            using var sut = new AudioService(
                ImmediateUiDispatcher.Instance,
                settingsService: CreateDefaultSettingsService(),
                outputFactory: factory);
            sut.UpdateAudioOutputSettings(
                AudioOutputMode.WasapiExclusive,
                followSourceSampleRate: true,
                DsdOutputMode.PcmConversion);

            Assert.True(await sut.PlayTrackAsync(validTrack));
            ExclusiveTrackingWavePlayer activePlayer = factory.GetExclusivePlayersSnapshot()[0];

            // Act
            bool startedCorrupt = await sut.PlayTrackAsync(corruptTrack);

            // Assert
            Assert.False(startedCorrupt);
            Assert.True(sut.IsPlaying);
            Assert.False(activePlayer.Disposed);
            Assert.Equal(1, factory.ActiveExclusiveCount);
            Assert.Equal("WASAPI 排他モード", sut.ActiveOutputStatusText);
        }
        finally
        {
            if (File.Exists(corruptPath))
            {
                try
                {
                    File.Delete(corruptPath);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    /// <summary>
    /// WASAPI 排他再生中に 2 曲目が旧出力を先行解放した直後に 3 曲目（破損ファイルによる準備失敗）へ追い越された場合、
    /// PlaybackStateChanged(false) が確実に 1 回通知されて停止状態へ整合し、リーク 0 かつ次回排他再生可能であることを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_WASAPI排他先行解放後に破損ファイル要求で追い越し時_停止通知が発火しリークしないこと()
    {
        // Arrange
        using var secondInitEntered = new ManualResetEventSlim(false);
        using var allowSecondInitToFinish = new ManualResetEventSlim(false);

        var factory = new SingleOccupancyExclusiveOutputFactory(
            onBeforeExclusiveInit: initSequence =>
            {
                if (initSequence == 2)
                {
                    secondInitEntered.Set();
                    Assert.True(allowSecondInitToFinish.Wait(TimeSpan.FromSeconds(5)));
                }
            });

        var track1 = CreateTestTrack("Overtake Corrupt Track 1");
        var track2 = CreateTestTrack("Overtake Corrupt Track 2");
        var track4 = CreateTestTrack("Overtake Corrupt Recovery Track 4");
        string corruptPath = Path.Combine(Path.GetTempPath(), $"AudioOutputFactoryOvertakeCorrupt_{Guid.NewGuid():N}.wav");
        await File.WriteAllBytesAsync(corruptPath, [0x01, 0x02, 0x03, 0x04]);

        try
        {
            var corruptTrack3 = new Track(
                id: TrackId.New(),
                filePath: AudioPath.Create(corruptPath),
                title: "Corrupt Track 3",
                artist: "Test Artist",
                album: "Test Album",
                duration: TimeSpan.FromSeconds(0.5),
                year: 2026,
                trackNumber: 3,
                bitrate: 1411,
                sampleRate: 44100,
                bitsPerSample: 16,
                format: "WAV",
                genre: "Test");

            using var sut = new AudioService(
                ImmediateUiDispatcher.Instance,
                settingsService: CreateDefaultSettingsService(),
                outputFactory: factory);
            sut.UpdateAudioOutputSettings(
                AudioOutputMode.WasapiExclusive,
                followSourceSampleRate: true,
                DsdOutputMode.PcmConversion);

            Assert.True(await sut.PlayTrackAsync(track1));
            ExclusiveTrackingWavePlayer firstPlayer = factory.GetExclusivePlayersSnapshot()[0];

            int stateFalseCount = 0;
            sut.PlaybackStateChanged += playing =>
            {
                if (!playing)
                {
                    Interlocked.Increment(ref stateFalseCount);
                }
            };

            // Act: 2 曲目が曲 1 を先行解放して初期化中のタイミングで破損曲 3 が追い越す
            Task<bool> playTrack2Task = sut.PlayTrackAsync(track2);
            Assert.True(secondInitEntered.Wait(TimeSpan.FromSeconds(5)));
            Assert.True(firstPlayer.Disposed);
            Assert.Equal(0, factory.ActiveExclusiveCount);

            Task<bool> playTrack3Task = sut.PlayTrackAsync(corruptTrack3);
            bool started3 = await playTrack3Task;
            allowSecondInitToFinish.Set();
            bool started2 = await playTrack2Task;

            // Assert: 誰からも停止通知が欠落せずちょうど 1 回発火し、リーク 0 かつ次回排他再生可能
            Assert.False(started2);
            Assert.False(started3);
            Assert.False(sut.IsPlaying);
            Assert.False(sut.IsPaused);
            Assert.Equal(1, stateFalseCount);
            Assert.Equal(0, factory.ActiveExclusiveCount);
            Assert.All(factory.GetExclusivePlayersSnapshot(), p => Assert.True(p.Disposed));

            Assert.True(await sut.PlayTrackAsync(track4));
            Assert.True(sut.IsPlaying);
            Assert.Equal("WASAPI 排他モード", sut.ActiveOutputStatusText);
            Assert.Equal(1, factory.ActiveExclusiveCount);
            Assert.Equal(1, factory.MaxConcurrentExclusiveCount);
        }
        finally
        {
            if (File.Exists(corruptPath))
            {
                try
                {
                    File.Delete(corruptPath);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    /// <summary>
    /// WASAPI 排他再生中に 2 曲目が旧出力を先行解放した直後に 3 曲目（全出力バックエンド初期化失敗）へ追い越された場合、
    /// PlaybackStateChanged(false) が確実に 1 回通知されて停止状態へ整合し、リーク 0 かつ次回排他再生可能であることを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_WASAPI排他先行解放後に出力初期化失敗要求で追い越し時_停止通知が発火しリークしないこと()
    {
        // Arrange
        using var secondInitEntered = new ManualResetEventSlim(false);
        using var allowSecondInitToFinish = new ManualResetEventSlim(false);

        var factory = new SingleOccupancyExclusiveOutputFactory(
            onBeforeExclusiveInit: initSequence =>
            {
                if (initSequence == 2)
                {
                    secondInitEntered.Set();
                    Assert.True(allowSecondInitToFinish.Wait(TimeSpan.FromSeconds(5)));
                }
            },
            shouldFailAllBackends: createCallCount => createCallCount == 3);

        var track1 = CreateTestTrack("Overtake OutputFail Track 1");
        var track2 = CreateTestTrack("Overtake OutputFail Track 2");
        var track3 = CreateTestTrack("Overtake OutputFail Track 3");
        var track4 = CreateTestTrack("Overtake OutputFail Recovery Track 4");

        using var sut = new AudioService(
            ImmediateUiDispatcher.Instance,
            settingsService: CreateDefaultSettingsService(),
            outputFactory: factory);
        sut.UpdateAudioOutputSettings(
            AudioOutputMode.WasapiExclusive,
            followSourceSampleRate: true,
            DsdOutputMode.PcmConversion);

        Assert.True(await sut.PlayTrackAsync(track1));
        ExclusiveTrackingWavePlayer firstPlayer = factory.GetExclusivePlayersSnapshot()[0];

        int stateFalseCount = 0;
        sut.PlaybackStateChanged += playing =>
        {
            if (!playing)
            {
                Interlocked.Increment(ref stateFalseCount);
            }
        };

        // Act: 2 曲目が曲 1 を先行解放して初期化中のタイミングで、出力初期化が全失敗する 3 曲目が追い越す
        Task<bool> playTrack2Task = sut.PlayTrackAsync(track2);
        Assert.True(secondInitEntered.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(firstPlayer.Disposed);

        Task<bool> playTrack3Task = sut.PlayTrackAsync(track3);
        allowSecondInitToFinish.Set();

        bool started2 = await playTrack2Task;
        bool started3 = await playTrack3Task;

        // Assert: 停止通知が 1 回発火し、リーク 0 かつ次回排他再生可能
        Assert.False(started2);
        Assert.False(started3);
        Assert.False(sut.IsPlaying);
        Assert.False(sut.IsPaused);
        Assert.Equal(1, stateFalseCount);
        Assert.Equal(0, factory.ActiveExclusiveCount);
        Assert.All(factory.GetExclusivePlayersSnapshot(), p => Assert.True(p.Disposed));

        Assert.True(await sut.PlayTrackAsync(track4));
        Assert.True(sut.IsPlaying);
        Assert.Equal("WASAPI 排他モード", sut.ActiveOutputStatusText);
        Assert.Equal(1, factory.ActiveExclusiveCount);
        Assert.Equal(1, factory.MaxConcurrentExclusiveCount);
    }

    /// <summary>
    /// WASAPI 排他再生中に 2 曲目が旧出力を先行解放した直後に 3 曲目が追い越してキャンセル終了した場合、
    /// OperationCanceledException 送出前に PlaybackStateChanged(false) が確実に 1 回通知されリーク 0 であることを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_WASAPI排他先行解放後にキャンセル要求で追い越し時_停止通知が発火しリークしないこと()
    {
        // Arrange
        using var secondInitEntered = new ManualResetEventSlim(false);
        using var allowSecondInitToFinish = new ManualResetEventSlim(false);
        using var thirdCts = new CancellationTokenSource();

        int settingsLoadCount = 0;
        var settingsMock = new Mock<ISettingsService>();
        settingsMock
            .Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                // 3 回目（3 曲目の準備中）でキャンセルさせる
                if (Interlocked.Increment(ref settingsLoadCount) == 3)
                {
                    thirdCts.Cancel();
                }

                return new AppSettings();
            });

        var factory = new SingleOccupancyExclusiveOutputFactory(
            onBeforeExclusiveInit: initSequence =>
            {
                if (initSequence == 2)
                {
                    secondInitEntered.Set();
                    Assert.True(allowSecondInitToFinish.Wait(TimeSpan.FromSeconds(5)));
                }
            });

        var track1 = CreateTestTrack("Overtake Cancel Track 1");
        var track2 = CreateTestTrack("Overtake Cancel Track 2");
        var track3 = CreateTestTrack("Overtake Cancel Track 3");
        var track4 = CreateTestTrack("Overtake Cancel Recovery Track 4");

        using var sut = new AudioService(
            ImmediateUiDispatcher.Instance,
            settingsService: settingsMock.Object,
            outputFactory: factory);
        sut.UpdateAudioOutputSettings(
            AudioOutputMode.WasapiExclusive,
            followSourceSampleRate: true,
            DsdOutputMode.PcmConversion);

        Assert.True(await sut.PlayTrackAsync(track1));
        ExclusiveTrackingWavePlayer firstPlayer = factory.GetExclusivePlayersSnapshot()[0];

        int stateFalseCount = 0;
        sut.PlaybackStateChanged += playing =>
        {
            if (!playing)
            {
                Interlocked.Increment(ref stateFalseCount);
            }
        };

        // Act: 2 曲目が曲 1 を先行解放して初期化中のタイミングで、準備中にキャンセルされる 3 曲目が追い越す
        Task<bool> playTrack2Task = sut.PlayTrackAsync(track2);
        Assert.True(secondInitEntered.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(firstPlayer.Disposed);

        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.PlayTrackAsync(track3, thirdCts.Token));
        allowSecondInitToFinish.Set();
        bool started2 = await playTrack2Task;

        // Assert: キャンセル終了でも停止通知が 1 回発火し、リーク 0 かつ次回排他再生可能
        Assert.False(started2);
        Assert.False(sut.IsPlaying);
        Assert.False(sut.IsPaused);
        Assert.Equal(1, stateFalseCount);
        Assert.Equal(0, factory.ActiveExclusiveCount);
        Assert.All(factory.GetExclusivePlayersSnapshot(), p => Assert.True(p.Disposed));

        Assert.True(await sut.PlayTrackAsync(track4));
        Assert.True(sut.IsPlaying);
        Assert.Equal("WASAPI 排他モード", sut.ActiveOutputStatusText);
        Assert.Equal(1, factory.ActiveExclusiveCount);
        Assert.Equal(1, factory.MaxConcurrentExclusiveCount);
    }

    /// <summary>
    /// 24-bit パック非対応で特定コンテナ（32-bit Extensible / 32-bit PCM / 24-bit in 32-bit / 24-bit Extensible / 24-bit PCM）のみ対応する
    /// 排他デバイスに対し、DoP 出力が対応コンテナへ切り替わって WasapiExclusiveEventSync（WasapiExclusiveWavePlayer ラップ維持）で成功することを検証します。
    /// </summary>
    [Theory]
    [InlineData(DoPContainerFormat.Pcm32Extensible, 32, 32, true)]
    [InlineData(DoPContainerFormat.Pcm32, 32, 32, false)]
    [InlineData(DoPContainerFormat.Pcm24In32Extensible, 32, 24, true)]
    [InlineData(DoPContainerFormat.Pcm24PackedExtensible, 24, 24, true)]
    [InlineData(DoPContainerFormat.Pcm24Packed, 24, 24, false)]
    public void CreateAndInitWaveProviderOutputDevice_DoPで対応コンテナが限定された排他デバイス時_該当コンテナへ切替えて排他初期化に成功すること(
        DoPContainerFormat expectedContainer,
        int acceptedContainerBits,
        int acceptedValidBits,
        bool requireExtensible)
    {
        // Arrange
        string dsfPath = CreateTempSyntheticDsfFile($"dop_neg_{expectedContainer}.dsf");
        using var dopProvider = new DsdDoPWaveProvider(dsfPath);
        var createdExclusivePlayers = new List<FakeWavePlayer>();
        bool sharedCalled = false;

        var sut = new AudioOutputFactory(
            wasapiSharedCreator: _ =>
            {
                sharedCalled = true;
                return new FakeWavePlayer();
            },
            wasapiExclusiveCreator: _ =>
            {
                var player = new FakeWavePlayer(initValidator: provider =>
                {
                    WaveFormat wf = provider.WaveFormat;
                    bool isExtensible = wf is PcmWaveFormatExtensible;
                    int validBits = wf is PcmWaveFormatExtensible ext ? ext.ValidBitsPerSample : wf.BitsPerSample;
                    bool matches = wf.BitsPerSample == acceptedContainerBits
                        && validBits == acceptedValidBits
                        && isExtensible == requireExtensible;
                    return matches ? null : new NotSupportedException($"Unsupported DoP container: {wf}");
                });
                createdExclusivePlayers.Add(player);
                return player;
            },
            waveOutCreator: _ => new FakeWavePlayer());

        // Act
        AudioOutputCreationResult result = sut.CreateAndInitWaveProviderOutputDevice(
            dopProvider,
            latencyMs: 100,
            outputMode: AudioOutputMode.WasapiExclusive,
            allowFallback: false);

        // Assert
        Assert.Equal(AudioOutputBackend.WasapiExclusiveEventSync, result.Backend);
        Assert.False(result.IsFallback);
        Assert.Null(result.FallbackReason);
        Assert.False(sharedCalled);
        Assert.Equal(expectedContainer, dopProvider.ContainerFormat);

        var wrappedPlayer = Assert.IsType<WasapiExclusiveWavePlayer>(result.OutputDevice);
        var activePlayer = Assert.IsType<FakeWavePlayer>(wrappedPlayer.InnerPlayer);
        Assert.False(activePlayer.Disposed);
        Assert.NotNull(activePlayer.InitializedWaveFormat);
        Assert.Equal(acceptedContainerBits, activePlayer.InitializedWaveFormat!.BitsPerSample);
        Assert.Equal(requireExtensible, activePlayer.InitializedWaveFormat is PcmWaveFormatExtensible);

        foreach (FakeWavePlayer player in createdExclusivePlayers)
        {
            if (!ReferenceEquals(player, activePlayer))
            {
                Assert.True(player.Disposed);
            }
        }

        result.OutputDevice.Dispose();
    }

    /// <summary>
    /// DoP 排他初期化の事前照会で 24-bit in 32-bit PCM (Extensible) のみ対応と判定された場合、
    /// 1 回の排他デバイス生成で該当コンテナのみ試行して成功することを検証します。
    /// </summary>
    [Fact]
    public void CreateAndInitWaveProviderOutputDevice_DoP事前照会で24bitIn32bitのみ対応時_対象コンテナのみ試行して成功すること()
    {
        // Arrange
        string dsfPath = CreateTempSyntheticDsfFile("dop_probe_24in32.dsf");
        using var dopProvider = new DsdDoPWaveProvider(dsfPath);
        int exclusiveCreateCount = 0;
        FakeWavePlayer? createdPlayer = null;

        var sut = new AudioOutputFactory(
            wasapiSharedCreator: _ => new FakeWavePlayer(),
            wasapiExclusiveCreator: _ =>
            {
                exclusiveCreateCount++;
                createdPlayer = new FakeWavePlayer();
                return createdPlayer;
            },
            waveOutCreator: _ => new FakeWavePlayer(),
            exclusiveFormatSupportChecker: wf =>
                wf is PcmWaveFormatExtensible ext && ext.BitsPerSample == 32 && ext.ValidBitsPerSample == 24);

        // Act
        AudioOutputCreationResult result = sut.CreateAndInitWaveProviderOutputDevice(
            dopProvider,
            latencyMs: 100,
            outputMode: AudioOutputMode.WasapiExclusive,
            allowFallback: false);

        // Assert
        Assert.Equal(AudioOutputBackend.WasapiExclusiveEventSync, result.Backend);
        Assert.False(result.IsFallback);
        Assert.Equal(1, exclusiveCreateCount);
        Assert.Equal(DoPContainerFormat.Pcm24In32Extensible, dopProvider.ContainerFormat);
        Assert.NotNull(createdPlayer);
        var extFormat = Assert.IsType<PcmWaveFormatExtensible>(createdPlayer!.InitializedWaveFormat);
        Assert.Equal(32, extFormat.BitsPerSample);
        Assert.Equal(24, extFormat.ValidBitsPerSample);
        Assert.IsType<WasapiExclusiveWavePlayer>(result.OutputDevice);
        result.OutputDevice.Dispose();
    }

    /// <summary>
    /// 全 DoP コンテナ候補が非対応（事前照会全非対応および直接試行全失敗）または共有モード要求時は、
    /// 共有モードや WaveOut へフォールバックせず例外を送出し全失敗デバイスを破棄することを検証します。
    /// </summary>
    [Fact]
    public void CreateAndInitWaveProviderOutputDevice_DoP全候補非対応および非排他指定時_共有フォールバックせず例外送出すること()
    {
        // Arrange: 1) 事前照会で全候補非対応
        string dsfPath = CreateTempSyntheticDsfFile("dop_unsupported.dsf");
        using var dopProvider1 = new DsdDoPWaveProvider(dsfPath);
        int probeExclusiveCreateCount = 0;
        bool probeSharedCalled = false;
        var probeFactory = new AudioOutputFactory(
            wasapiSharedCreator: _ =>
            {
                probeSharedCalled = true;
                return new FakeWavePlayer();
            },
            wasapiExclusiveCreator: _ =>
            {
                probeExclusiveCreateCount++;
                return new FakeWavePlayer();
            },
            waveOutCreator: _ => new FakeWavePlayer(),
            exclusiveFormatSupportChecker: _ => false);

        // Act & Assert: 1) 排他デバイス未生成・共有未呼出で NotSupportedException
        Assert.Throws<NotSupportedException>(() => probeFactory.CreateAndInitWaveProviderOutputDevice(
            dopProvider1,
            latencyMs: 100,
            outputMode: AudioOutputMode.WasapiExclusive,
            allowFallback: false));
        Assert.Equal(0, probeExclusiveCreateCount);
        Assert.False(probeSharedCalled);

        // Arrange: 2) 直接試行で全 5 候補が NotSupportedException
        using var dopProvider2 = new DsdDoPWaveProvider(dsfPath);
        var failedPlayers = new List<FakeWavePlayer>();
        bool directSharedCalled = false;
        var directFactory = new AudioOutputFactory(
            wasapiSharedCreator: _ =>
            {
                directSharedCalled = true;
                return new FakeWavePlayer();
            },
            wasapiExclusiveCreator: _ =>
            {
                var p = new FakeWavePlayer(initValidator: _ => new NotSupportedException("Unsupported DoP format"));
                failedPlayers.Add(p);
                return p;
            },
            waveOutCreator: _ => new FakeWavePlayer());

        // Act & Assert: 2) 全 5 候補試行後に例外送出・共有未呼出・全失敗デバイス破棄
        Assert.Throws<NotSupportedException>(() => directFactory.CreateAndInitWaveProviderOutputDevice(
            dopProvider2,
            latencyMs: 100,
            outputMode: AudioOutputMode.WasapiExclusive,
            allowFallback: false));
        Assert.Equal(5, failedPlayers.Count);
        Assert.All(failedPlayers, p => Assert.True(p.Disposed));
        Assert.False(directSharedCalled);

        // Act & Assert: 3) 誤って共有モードを指定しても CN-PLY-INV-005 により拒否されること
        Assert.Throws<NotSupportedException>(() => directFactory.CreateAndInitWaveProviderOutputDevice(
            dopProvider2,
            latencyMs: 100,
            outputMode: AudioOutputMode.WasapiShared,
            allowFallback: true));
        Assert.False(directSharedCalled);
    }

    /// <summary>
    /// DoP 排他初期化で他プロセス占有（AUDCLNT_E_DEVICE_IN_USE）や排他禁止（AUDCLNT_E_EXCLUSIVE_MODE_NOT_ALLOWED）が発生した場合、
    /// 後続の DoP コンテナ候補を打ち切って即座に例外送出することを検証します。
    /// </summary>
    [Theory]
    [InlineData(unchecked((int)0x8889000A))]
    [InlineData(unchecked((int)0x8889000E))]
    public void CreateAndInitWaveProviderOutputDevice_DoP排他不可COMException発生時_後続候補を打ち切って例外送出すること(int hresult)
    {
        // Arrange
        string dsfPath = CreateTempSyntheticDsfFile($"dop_com_err_{hresult:X}.dsf");
        using var dopProvider = new DsdDoPWaveProvider(dsfPath);
        int exclusiveCreateCount = 0;
        bool sharedCalled = false;

        var sut = new AudioOutputFactory(
            wasapiSharedCreator: _ =>
            {
                sharedCalled = true;
                return new FakeWavePlayer();
            },
            wasapiExclusiveCreator: _ =>
            {
                exclusiveCreateCount++;
                return new FakeWavePlayer(initValidator: _ => Marshal.GetExceptionForHR(hresult));
            },
            waveOutCreator: _ => new FakeWavePlayer());

        // Act & Assert
        Assert.Throws<COMException>(() => sut.CreateAndInitWaveProviderOutputDevice(
            dopProvider,
            latencyMs: 100,
            outputMode: AudioOutputMode.WasapiExclusive,
            allowFallback: false));
        Assert.Equal(1, exclusiveCreateCount);
        Assert.False(sharedCalled);
    }

    /// <summary>
    /// 24-bit パック PCM 非対応・32-bit 整数 PCM のみ対応する排他デバイスに対して AudioService で DSF を DoP 再生した際、
    /// PCM 変換へフォールバックせず DoP v1.1 ネイティブ出力（WASAPI DoP / IsBitExact=true / 32-bit コンテナ）で成功することを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_24bitパック非対応かつ32bitPCMのみ対応デバイスでDoP再生時_32bitコンテナでDoPネイティブ出力に成功すること()
    {
        // Arrange
        string dsfPath = CreateTempSyntheticDsfFile("dop_32bit_service_success.dsf");
        int sharedCreateCount = 0;
        FakeWavePlayer? acceptedExclusivePlayer = null;

        var factory = new AudioOutputFactory(
            wasapiSharedCreator: _ =>
            {
                sharedCreateCount++;
                return new FakeWavePlayer();
            },
            wasapiExclusiveCreator: _ =>
            {
                var player = new FakeWavePlayer(initValidator: provider =>
                {
                    WaveFormat wf = provider.WaveFormat;
                    bool is32BitPcm = wf.BitsPerSample == 32
                        && (wf.Encoding == WaveFormatEncoding.Pcm
                            || (wf is PcmWaveFormatExtensible ext && ext.SubFormat == PcmWaveFormatExtensible.PcmSubFormat));
                    return is32BitPcm ? null : new NotSupportedException($"24-bit packed not supported: {wf}");
                });
                acceptedExclusivePlayer = player;
                return player;
            },
            waveOutCreator: _ => new FakeWavePlayer(),
            exclusiveFormatSupportChecker: wf =>
                wf.BitsPerSample == 32 && wf is PcmWaveFormatExtensible ext && ext.ValidBitsPerSample == 32);

        using var sut = new AudioService(
            ImmediateUiDispatcher.Instance,
            settingsService: CreateDefaultSettingsService(),
            outputFactory: factory);
        sut.UpdateAudioOutputSettings(
            AudioOutputMode.WasapiExclusive,
            followSourceSampleRate: true,
            DsdOutputMode.DoP);
        var dsfTrack = new Track { FilePath = dsfPath, Title = "DoP 32-bit Container Track", Format = "DSF" };

        // Act
        bool started = await sut.PlayTrackAsync(dsfTrack);
        AudioSignalPathInfo signalPath = sut.GetCurrentSignalPathInfo();

        // Assert
        Assert.True(started);
        Assert.True(sut.IsPlaying);
        Assert.True(sut.IsDoPActive);
        Assert.Equal("WASAPI DoP", signalPath.OutputModeLabel);
        Assert.True(signalPath.IsBitExact);
        Assert.Equal(0, sharedCreateCount);
        Assert.NotNull(acceptedExclusivePlayer);
        Assert.Equal(32, acceptedExclusivePlayer!.InitializedWaveFormat?.BitsPerSample);
        Assert.Equal(176_400, acceptedExclusivePlayer.InitializedWaveFormat?.SampleRate);
    }

    /// <summary>
    /// 全 DoP コンテナ候補が非対応の排他デバイスに対して AudioService で DSF を DoP 再生した際、
    /// 共有ミキサーへ DoP を通さずリアルタイム PCM 変換へ安全にフォールバックすることを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_DoP全コンテナ非対応デバイス時_共有へDoPを通さずPCM変換へフォールバックすること()
    {
        // Arrange: DoP の 176.4kHz 排他全候補を拒否し、PCM 変換経路（共有）は受け付ける
        string dsfPath = CreateTempSyntheticDsfFile("dop_all_containers_fail_fallback.dsf");
        int sharedCreateCount = 0;
        var sharedInitFormats = new List<WaveFormat>();

        var factory = new AudioOutputFactory(
            wasapiSharedCreator: _ => new FakeWavePlayer(initValidator: provider =>
            {
                sharedCreateCount++;
                sharedInitFormats.Add(provider.WaveFormat);
                return null;
            }),
            wasapiExclusiveCreator: _ => new FakeWavePlayer(initValidator: _ =>
                new NotSupportedException("DoP containers are not supported")),
            waveOutCreator: _ => new FakeWavePlayer(),
            exclusiveFormatSupportChecker: _ => false);

        using var sut = new AudioService(
            ImmediateUiDispatcher.Instance,
            settingsService: CreateDefaultSettingsService(),
            outputFactory: factory);
        sut.UpdateAudioOutputSettings(
            AudioOutputMode.WasapiExclusive,
            followSourceSampleRate: true,
            DsdOutputMode.DoP);
        var dsfTrack = new Track { FilePath = dsfPath, Title = "DoP All Unsupported Track", Format = "DSF" };

        // Act
        bool started = await sut.PlayTrackAsync(dsfTrack);

        // Assert: DoP は無効化され PCM 変換フォールバック（32-bit float 共有）で再生開始していること
        Assert.True(started);
        Assert.True(sut.IsPlaying);
        Assert.False(sut.IsDoPActive);
        Assert.Contains("PCM 変換へフォールバック", sut.ActiveOutputStatusText, StringComparison.Ordinal);
        Assert.Equal(1, sharedCreateCount);
        Assert.Single(sharedInitFormats);
        Assert.Equal(WaveFormatEncoding.IeeeFloat, sharedInitFormats[0].Encoding);
    }

    private string CreateTempSyntheticDsfFile(string fileName)
    {
        string path = Path.Combine(Path.GetTempPath(), $"AudioOutputFactoryTest_{Guid.NewGuid():N}_{fileName}");
        const int sampleRate = 2_822_400;
        const int channels = 2;
        const int blockSizePerChannel = 64;
        const int blocksCount = 4;
        long audioDataBytes = (long)blockSizePerChannel * channels * blocksCount;
        ulong sampleCountPerChannel = (ulong)blockSizePerChannel * blocksCount * 8UL;
        ulong dataChunkSize = 12UL + (ulong)audioDataBytes;
        ulong totalFileSize = 28UL + 52UL + dataChunkSize;

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
        bw.Write("DSD "u8.ToArray());
        bw.Write(28UL);
        bw.Write(totalFileSize);
        bw.Write(0UL);

        bw.Write("fmt "u8.ToArray());
        bw.Write(52UL);
        bw.Write(1U);
        bw.Write(0U);
        bw.Write(2U);
        bw.Write((uint)channels);
        bw.Write((uint)sampleRate);
        bw.Write(1U);
        bw.Write(sampleCountPerChannel);
        bw.Write((uint)blockSizePerChannel);
        bw.Write(0U);

        bw.Write("data"u8.ToArray());
        bw.Write(dataChunkSize);
        for (int b = 0; b < blocksCount; b++)
        {
            for (int ch = 0; ch < channels; ch++)
            {
                for (int i = 0; i < blockSizePerChannel; i++)
                {
                    bw.Write((byte)0x69);
                }
            }
        }

        bw.Flush();
        File.WriteAllBytes(path, ms.ToArray());
        _tempAdditionalFiles.Add(path);
        return path;
    }

    private static ISettingsService CreateDefaultSettingsService()
    {
        var settingsMock = new Mock<ISettingsService>();
        settingsMock
            .Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppSettings());
        return settingsMock.Object;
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

    /// <summary>
    /// 出力デバイス ID 指定時に WASAPI 共有・排他・WaveOut の各生成デリゲートへ対象デバイス ID が渡されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(AudioOutputMode.WasapiShared, AudioOutputBackend.WasapiSharedEventSync)]
    [InlineData(AudioOutputMode.WasapiExclusive, AudioOutputBackend.WasapiExclusiveEventSync)]
    [InlineData(AudioOutputMode.WaveOut, AudioOutputBackend.WaveOutEvent)]
    public void CreateAndInitOutputDevice_出力デバイスID指定時_各出力モードへ対象デバイスIDが引き渡されること(
        AudioOutputMode mode,
        AudioOutputBackend expectedBackend)
    {
        // Arrange
        string? capturedDeviceId = null;
        var sut = new AudioOutputFactory(
            wasapiSharedCreator: (deviceId, _) =>
            {
                capturedDeviceId = deviceId;
                return new FakeWavePlayer();
            },
            wasapiExclusiveCreator: (deviceId, _) =>
            {
                capturedDeviceId = deviceId;
                return new FakeWavePlayer();
            },
            waveOutCreator: (deviceId, _) =>
            {
                capturedDeviceId = deviceId;
                return new FakeWavePlayer();
            },
            exclusiveFormatFilter: null,
            deviceAvailabilityChecker: _ => true);

        // Act
        var result = sut.CreateAndInitOutputDevice(new DummySampleProvider(), 100, mode, "dev-usb-dac");

        // Assert
        using (result.OutputDevice)
        {
            Assert.Equal(expectedBackend, result.Backend);
            Assert.Equal("dev-usb-dac", capturedDeviceId);
            Assert.False(result.IsFallback);
            Assert.Null(result.FallbackReason);
        }
    }

    /// <summary>
    /// 保存済み出力デバイスが未接続（非アクティブ）の場合、例外でクラッシュせずシステム既定デバイスへ安全にフォールバックし、
    /// IsFallback=true およびフォールバック理由が設定されることを検証します。
    /// </summary>
    [Fact]
    public void CreateAndInitOutputDevice_指定デバイス未接続時_システム既定デバイスへ安全にフォールバックすること()
    {
        // Arrange
        var requestedIds = new List<string?>();
        var sut = new AudioOutputFactory(
            wasapiSharedCreator: (deviceId, _) =>
            {
                requestedIds.Add(deviceId);
                return new FakeWavePlayer();
            },
            wasapiExclusiveCreator: (_, _) => new FakeWavePlayer(),
            waveOutCreator: (_, _) => new FakeWavePlayer(),
            exclusiveFormatFilter: null,
            deviceAvailabilityChecker: _ => false);

        // Act
        var result = sut.CreateAndInitOutputDevice(new DummySampleProvider(), 100, AudioOutputMode.WasapiShared, "disconnected-dac");

        // Assert
        using (result.OutputDevice)
        {
            Assert.Equal(AudioOutputBackend.WasapiSharedEventSync, result.Backend);
            Assert.True(result.IsFallback);
            Assert.False(string.IsNullOrWhiteSpace(result.FallbackReason));
            Assert.Equal(new string?[] { null }, requestedIds);
        }
    }

    /// <summary>
    /// WaveOut モードで指定デバイスの初期化が失敗した場合に、システム既定デバイス（outputDeviceId = null）の WaveOut へフォールバックすることを検証します。
    /// </summary>
    [Fact]
    public void CreateAndInitOutputDevice_WaveOutモードで指定デバイス初期化失敗時_システム既定デバイスへフォールバックすること()
    {
        // Arrange
        var requestedIds = new List<string?>();
        var sut = new AudioOutputFactory(
            wasapiSharedCreator: (_, _) => new FakeWavePlayer(),
            wasapiExclusiveCreator: (_, _) => new FakeWavePlayer(),
            waveOutCreator: (deviceId, _) =>
            {
                requestedIds.Add(deviceId);
                if (deviceId != null)
                {
                    return new FakeWavePlayer(throwOnInit: true);
                }

                return new FakeWavePlayer();
            },
            exclusiveFormatFilter: null,
            deviceAvailabilityChecker: _ => true);

        // Act
        var result = sut.CreateAndInitOutputDevice(new DummySampleProvider(), 100, AudioOutputMode.WaveOut, "broken-waveout-dev");

        // Assert
        using (result.OutputDevice)
        {
            Assert.Equal(AudioOutputBackend.WaveOutEvent, result.Backend);
            Assert.True(result.IsFallback);
            Assert.False(string.IsNullOrWhiteSpace(result.FallbackReason));
            Assert.Equal(new string?[] { "broken-waveout-dev", null }, requestedIds);
        }
    }

    /// <summary>
    /// WASAPI FriendlyName と WinMM WaveOut ProductName（最大 31 文字切り詰め）の照合ロジックが
    /// 完全一致・前方一致・不一致フォールバック（-1）を正しく判定することを検証します。
    /// </summary>
    [Fact]
    public void MatchWaveOutDeviceNumber_完全一致および31文字切り詰め前方一致と不一致を正しく判定すること()
    {
        // Arrange
        string[] productNames =
        [
            "Speakers (Realtek(R) Audio)",
            "Headphones (Very Long USB DAC D"
        ];

        // Act
        int exact = AudioOutputFactory.MatchWaveOutDeviceNumber("Speakers (Realtek(R) Audio)", productNames);
        int truncatedPrefix = AudioOutputFactory.MatchWaveOutDeviceNumber("Headphones (Very Long USB DAC Device Pro 32bit)", productNames);
        int notFound = AudioOutputFactory.MatchWaveOutDeviceNumber("NonExistent HDMI Output", productNames);

        // Assert
        Assert.Equal(0, exact);
        Assert.Equal(1, truncatedPrefix);
        Assert.Equal(-1, notFound);
    }

    /// <summary>
    /// 再生中および一時停止中に出力デバイスを切り替えたとき、現在の再生位置と再生状態（Playing / Paused）を保持したまま
    /// 新しい出力デバイスでパイプラインが再初期化されることを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_再生中および一時停止中の出力デバイス切替_再生位置と再生状態を保持して再初期化すること()
    {
        // Arrange
        var createdDeviceIds = new List<string?>();
        var createdPlayers = new List<FakeWavePlayer>();
        var factory = new AudioOutputFactory(
            wasapiSharedCreator: (deviceId, _) =>
            {
                createdDeviceIds.Add(deviceId);
                var player = new FakeWavePlayer();
                createdPlayers.Add(player);
                return player;
            },
            wasapiExclusiveCreator: (_, _) => new FakeWavePlayer(),
            waveOutCreator: (_, _) => new FakeWavePlayer(),
            exclusiveFormatFilter: null,
            deviceAvailabilityChecker: _ => true);

        using var sut = new AudioService(
            uiDispatcher: ImmediateUiDispatcher.Instance,
            settingsService: CreateDefaultSettingsService(),
            outputFactory: factory);

        var track = CreateTestTrack("OutputSwitchTrack");
        bool started = await sut.PlayTrackAsync(track);
        Assert.True(started);

        // 再生位置を 50% へシーク
        sut.SeekTo(0.5);
        TimeSpan positionBeforeSwitch = sut.CurrentTime;
        Assert.True(positionBeforeSwitch > TimeSpan.Zero);

        // Act 1: 再生中に出力デバイスを dev-dac へ切替
        bool switchedWhilePlaying = await sut.UpdateOutputDeviceAsync("dev-dac");

        // Assert 1: 再生状態（Playing）と再生位置を保持し、dev-dac で再初期化されていること
        Assert.True(switchedWhilePlaying);
        Assert.True(sut.IsPlaying);
        Assert.Equal(new string?[] { null, "dev-dac" }, createdDeviceIds);
        Assert.True(Math.Abs((sut.CurrentTime - positionBeforeSwitch).TotalMilliseconds) < 100);
        Assert.True(createdPlayers[0].Disposed);

        // Act 2: 一時停止してからシステム既定（null）へ切替
        Assert.True(sut.Pause());
        Assert.True(sut.IsPaused);
        TimeSpan positionBeforePausedSwitch = sut.CurrentTime;

        bool switchedWhilePaused = await sut.UpdateOutputDeviceAsync(null);

        // Assert 2: 一時停止状態（Paused）と再生位置を保持し、システム既定（null）で再初期化されていること
        Assert.True(switchedWhilePaused);
        Assert.True(sut.IsPaused);
        Assert.False(sut.IsPlaying);
        Assert.Equal(new string?[] { null, "dev-dac", null }, createdDeviceIds);
        Assert.True(Math.Abs((sut.CurrentTime - positionBeforePausedSwitch).TotalMilliseconds) < 100);
    }

    /// <summary>
    /// 再生中の出力デバイス切替（A→B）で B のデバイス初期化が進行中（_outputDevice 一時解放中）に
    /// 続けて C へ切り替えた場合でも、B を追い越しキャンセルして最新選択の C で再生位置・状態を維持して再初期化されることを検証します。
    /// </summary>
    [Fact]
    public async Task AudioService_再生中の連続出力デバイス切替_先行初期化中でも最新デバイスへ追い越し再初期化されること()
    {
        // Arrange
        using var enteredDeviceBInit = new ManualResetEventSlim(false);
        using var releaseDeviceBInit = new ManualResetEventSlim(false);
        var createdPlayers = new List<(string? DeviceId, FakeWavePlayer Player)>();
        var sync = new object();

        var factory = new AudioOutputFactory(
            wasapiSharedCreator: (deviceId, _) =>
            {
                if (deviceId == "dev-b")
                {
                    enteredDeviceBInit.Set();
                    releaseDeviceBInit.Wait(TimeSpan.FromSeconds(5));
                }

                var player = new FakeWavePlayer();
                lock (sync)
                {
                    createdPlayers.Add((deviceId, player));
                }

                return player;
            },
            wasapiExclusiveCreator: (_, _) => new FakeWavePlayer(),
            waveOutCreator: (_, _) => new FakeWavePlayer(),
            exclusiveFormatFilter: null,
            deviceAvailabilityChecker: _ => true);

        using var sut = new AudioService(
            uiDispatcher: ImmediateUiDispatcher.Instance,
            settingsService: CreateDefaultSettingsService(),
            outputFactory: factory);

        var track = CreateTestTrack("RapidSwitchTrack");
        Assert.True(await sut.PlayTrackAsync(track));
        sut.SeekTo(0.4);
        TimeSpan positionBeforeSwitch = sut.CurrentTime;
        Assert.True(positionBeforeSwitch > TimeSpan.Zero);

        // Act: B への切替を開始し、B の初期化中（旧デバイス解放済み・_outputDevice == null）に C へ連続切替する
        Task<bool> switchToBTask = sut.UpdateOutputDeviceAsync("dev-b");
        Assert.True(enteredDeviceBInit.Wait(TimeSpan.FromSeconds(5)));

        Task<bool> switchToCTask = sut.UpdateOutputDeviceAsync("dev-c");
        releaseDeviceBInit.Set();

        bool switchToBResult = await switchToBTask;
        bool switchToCResult = await switchToCTask;

        // Assert: 先行の B は追い越しキャンセルされて破棄され、最新選択の C が再生中かつ位置保持で確定していること
        Assert.False(switchToBResult);
        Assert.True(switchToCResult);
        Assert.True(sut.IsPlaying);
        Assert.True(Math.Abs((sut.CurrentTime - positionBeforeSwitch).TotalMilliseconds) < 100);

        lock (sync)
        {
            Assert.Contains(createdPlayers, p => p.DeviceId == "dev-b" && p.Player.Disposed);
            Assert.Contains(createdPlayers, p => p.DeviceId == "dev-c" && !p.Player.Disposed && p.Player.PlaybackState == NAudio.Wave.PlaybackState.Playing);
        }
    }

    /// <summary>
    /// WaveOut モードで指定デバイスの製品名照合が不一致（-1）となった場合に、OS 既定デバイスへフォールバックし
    /// IsFallback=true および FallbackReason が設定されることを検証します。
    /// </summary>
    [Fact]
    public void CreateAndInitOutputDevice_WaveOutデバイス名照合不一致時_IsFallbackとFallbackReasonが設定されること()
    {
        // Arrange
        var requestedIds = new List<string?>();
        var sut = new AudioOutputFactory(
            wasapiSharedCreator: (_, _) => new FakeWavePlayer(),
            wasapiExclusiveCreator: (_, _) => new FakeWavePlayer(),
            waveOutCreator: (deviceId, _) =>
            {
                requestedIds.Add(deviceId);
                return new FakeWavePlayer();
            },
            exclusiveFormatFilter: null,
            deviceAvailabilityChecker: _ => true,
            waveOutDeviceNumberResolver: _ => -1);

        // Act
        var result = sut.CreateAndInitOutputDevice(new DummySampleProvider(), 100, AudioOutputMode.WaveOut, "unmatched-waveout-dev");

        // Assert
        using (result.OutputDevice)
        {
            Assert.Equal(AudioOutputBackend.WaveOutEvent, result.Backend);
            Assert.True(result.IsFallback);
            Assert.False(string.IsNullOrWhiteSpace(result.FallbackReason));
            Assert.Equal(new string?[] { null }, requestedIds);
        }
    }
}
