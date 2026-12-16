using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Infrastructure.Audio;
using NAudio.Wave;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Audio;

/// <summary>
/// <see cref="WasapiExclusiveWavePlayer"/> の一時停止時 DMA 停止変換・正常停止イベント抑止・例外停止転送・冪等性・スレッド安全性を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class WasapiExclusiveWavePlayerTests
{
    private sealed class DummyWaveProvider : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = new(44100, 16, 2);

        public int Read(byte[] buffer, int offset, int count) => 0;
    }

    private sealed class FakeInnerWavePlayer : IWavePlayer
    {
        private readonly object _lock = new();
        private readonly bool _raiseNormalStopOnStop;
        private readonly Exception? _exceptionOnStopEvent;
        private readonly Exception? _throwOnPlay;
        private readonly Exception? _throwOnStop;
        private readonly Action? _onBeforePlayCallback;
        private readonly Action? _onStopCallback;
        private NAudio.Wave.PlaybackState _playbackState = NAudio.Wave.PlaybackState.Stopped;
        private WaveFormat _outputWaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        private float _volume = 1.0f;
        private int _initCallCount;
        private int _playCallCount;
        private int _pauseCallCount;
        private int _stopCallCount;
        private int _disposeCallCount;

        public FakeInnerWavePlayer(
            bool raiseNormalStopOnStop = true,
            Exception? exceptionOnStopEvent = null,
            Action? onStopCallback = null,
            Action? onBeforePlayCallback = null,
            Exception? throwOnPlay = null,
            Exception? throwOnStop = null)
        {
            _raiseNormalStopOnStop = raiseNormalStopOnStop;
            _exceptionOnStopEvent = exceptionOnStopEvent;
            _onStopCallback = onStopCallback;
            _onBeforePlayCallback = onBeforePlayCallback;
            _throwOnPlay = throwOnPlay;
            _throwOnStop = throwOnStop;
        }

        public float Volume
        {
            get { lock (_lock) { return _volume; } }
            set { lock (_lock) { _volume = value; } }
        }

        public NAudio.Wave.PlaybackState PlaybackState
        {
            get { lock (_lock) { return _playbackState; } }
        }

        public WaveFormat OutputWaveFormat
        {
            get { lock (_lock) { return _outputWaveFormat; } }
        }

        public int InitCallCount
        {
            get { lock (_lock) { return _initCallCount; } }
        }

        public int PlayCallCount
        {
            get { lock (_lock) { return _playCallCount; } }
        }

        public int PauseCallCount
        {
            get { lock (_lock) { return _pauseCallCount; } }
        }

        public int StopCallCount
        {
            get { lock (_lock) { return _stopCallCount; } }
        }

        public int DisposeCallCount
        {
            get { lock (_lock) { return _disposeCallCount; } }
        }

        public bool HasPlaybackStoppedSubscribers => PlaybackStopped != null;

        public event EventHandler<StoppedEventArgs>? PlaybackStopped;

        public void Init(IWaveProvider waveProvider)
        {
            lock (_lock)
            {
                _initCallCount++;
                _outputWaveFormat = waveProvider.WaveFormat;
                _playbackState = NAudio.Wave.PlaybackState.Stopped;
            }
        }

        public void Play()
        {
            _onBeforePlayCallback?.Invoke();

            if (_throwOnPlay != null)
            {
                throw _throwOnPlay;
            }

            lock (_lock)
            {
                _playCallCount++;
                _playbackState = NAudio.Wave.PlaybackState.Playing;
            }
        }

        public void Pause()
        {
            lock (_lock)
            {
                _pauseCallCount++;
                _playbackState = NAudio.Wave.PlaybackState.Paused;
            }
        }

        public void Stop()
        {
            bool wasActive;
            lock (_lock)
            {
                _stopCallCount++;
                wasActive = _playbackState != NAudio.Wave.PlaybackState.Stopped;
                _playbackState = NAudio.Wave.PlaybackState.Stopped;
            }

            _onStopCallback?.Invoke();

            if (_throwOnStop != null)
            {
                throw _throwOnStop;
            }

            if (wasActive && (_raiseNormalStopOnStop || _exceptionOnStopEvent != null))
            {
                PlaybackStopped?.Invoke(this, new StoppedEventArgs(_exceptionOnStopEvent));
            }
        }

        public void RaisePlaybackStopped(Exception? exception = null, bool transitionToStopped = true)
        {
            if (transitionToStopped)
            {
                lock (_lock)
                {
                    _playbackState = NAudio.Wave.PlaybackState.Stopped;
                }
            }

            PlaybackStopped?.Invoke(this, new StoppedEventArgs(exception));
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _disposeCallCount++;
                _playbackState = NAudio.Wave.PlaybackState.Stopped;
            }
        }
    }

    /// <summary>
    /// コンストラクタに null を渡した場合に ArgumentNullException がスローされることを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_内部プレイヤーがnullの場合_ArgumentNullExceptionをスローすること()
    {
        // Arrange, Act & Assert
        Assert.Throws<ArgumentNullException>(() => new WasapiExclusiveWavePlayer(null!));
    }

    /// <summary>
    /// Init・OutputWaveFormat・Volume が内部デバイスへ正しく委譲され、null 引数で ArgumentNullException がスローされることを検証します。
    /// </summary>
    [Fact]
    public void Initとプロパティ_内部デバイスへ委譲されること()
    {
        // Arrange
        using var inner = new FakeInnerWavePlayer();
        using var sut = new WasapiExclusiveWavePlayer(inner);
        var provider = new DummyWaveProvider();

        // Act
        Assert.Throws<ArgumentNullException>(() => sut.Init(null!));
        sut.Init(provider);
        sut.Volume = 0.75f;

        // Assert
        Assert.Equal(1, inner.InitCallCount);
        Assert.Equal(provider.WaveFormat, sut.OutputWaveFormat);
        Assert.Equal(0.75f, sut.Volume);
        Assert.Equal(0.75f, inner.Volume);
        Assert.Equal(NAudio.Wave.PlaybackState.Stopped, sut.PlaybackState);
    }

    /// <summary>
    /// Play から Pause を呼ぶと内部デバイスの Pause ではなく Stop が呼ばれ、PlaybackState が Paused になり、正常停止 PlaybackStopped が外部へ誤発火しないことを検証します。
    /// </summary>
    [Fact]
    public void Pause_再生中に呼び出した場合_内部Stopを実行しPausedを維持して正常停止イベントを抑止すること()
    {
        // Arrange
        using var inner = new FakeInnerWavePlayer(raiseNormalStopOnStop: true);
        using var sut = new WasapiExclusiveWavePlayer(inner);
        int stoppedEventCount = 0;
        sut.PlaybackStopped += (_, _) => Interlocked.Increment(ref stoppedEventCount);

        sut.Play();
        Assert.Equal(NAudio.Wave.PlaybackState.Playing, sut.PlaybackState);

        // Act
        sut.Pause();

        // Assert
        Assert.Equal(NAudio.Wave.PlaybackState.Paused, sut.PlaybackState);
        Assert.Equal(NAudio.Wave.PlaybackState.Stopped, inner.PlaybackState);
        Assert.Equal(1, inner.StopCallCount);
        Assert.Equal(0, inner.PauseCallCount);
        Assert.Equal(0, stoppedEventCount);
    }

    /// <summary>
    /// Pause の内部 Stop 完了後に非同期遅延して正常停止 PlaybackStopped が到着しても、Paused 状態を維持して外部へ転送しないことを検証します。
    /// </summary>
    [Fact]
    public void Pause_内部Stop後に遅延正常停止イベントが到着した場合_抑止されPausedを維持すること()
    {
        // Arrange
        using var inner = new FakeInnerWavePlayer(raiseNormalStopOnStop: false);
        using var sut = new WasapiExclusiveWavePlayer(inner);
        int stoppedEventCount = 0;
        sut.PlaybackStopped += (_, _) => Interlocked.Increment(ref stoppedEventCount);

        sut.Play();
        sut.Pause();

        // Act: Stop 復帰後に遅れて正常停止イベントが発火（SynchronizationContext.Post 相当）
        inner.RaisePlaybackStopped(exception: null);

        // Assert
        Assert.Equal(NAudio.Wave.PlaybackState.Paused, sut.PlaybackState);
        Assert.Equal(0, stoppedEventCount);
    }

    /// <summary>
    /// Pause 後に Play を呼ぶと内部デバイスの Play が再呼び出しされて Playing に復帰し、その後の曲末尾 EOF 正常停止イベントは外部へ正しく転送されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Play_一時停止から再開した場合_Playingへ復帰し後続のEOF正常停止イベントが外部へ転送されること(bool raiseNormalStopOnStop)
    {
        // Arrange
        using var inner = new FakeInnerWavePlayer(raiseNormalStopOnStop: raiseNormalStopOnStop);
        using var sut = new WasapiExclusiveWavePlayer(inner);
        var forwardedEvents = new List<StoppedEventArgs>();
        sut.PlaybackStopped += (_, args) => forwardedEvents.Add(args);

        sut.Play();
        sut.Pause();
        Assert.Equal(NAudio.Wave.PlaybackState.Paused, sut.PlaybackState);

        // Act: 再開
        sut.Play();

        // Assert: 再開状態確認
        Assert.Equal(NAudio.Wave.PlaybackState.Playing, sut.PlaybackState);
        Assert.Equal(2, inner.PlayCallCount);
        Assert.Empty(forwardedEvents);

        // Act: 曲末尾 EOF による正常停止
        inner.RaisePlaybackStopped(exception: null);

        // Assert: 正規の完奏停止は抑止されず外部へ転送され、論理状態は Stopped へ遷移する
        Assert.Equal(NAudio.Wave.PlaybackState.Stopped, sut.PlaybackState);
        Assert.Single(forwardedEvents);
        Assert.Null(forwardedEvents[0].Exception);
    }

    /// <summary>
    /// Pause 直後に Play で再開したあと、旧 Pause 由来の遅延正常停止イベントが到着しても再生状態を維持して外部へ誤転送しないことを検証します。
    /// </summary>
    [Fact]
    public void Play_Pause直後の再開後に旧停止イベントが遅延到着した場合_再生状態を維持し誤転送しないこと()
    {
        // Arrange
        using var inner = new FakeInnerWavePlayer(raiseNormalStopOnStop: false);
        using var sut = new WasapiExclusiveWavePlayer(inner);
        int stoppedEventCount = 0;
        sut.PlaybackStopped += (_, _) => Interlocked.Increment(ref stoppedEventCount);

        sut.Play();
        sut.Pause();
        sut.Play();
        Assert.Equal(NAudio.Wave.PlaybackState.Playing, inner.PlaybackState);

        // Act: 内部デバイスは既に再 Play 中だが、旧 Stop 時の遅延通知のみ届くケース
        inner.RaisePlaybackStopped(exception: null, transitionToStopped: false);

        // Assert
        Assert.Equal(NAudio.Wave.PlaybackState.Playing, sut.PlaybackState);
        Assert.Equal(0, stoppedEventCount);
    }

    /// <summary>
    /// 意図的 Pause 中の内部 Stop 処理で例外付き PlaybackStopped が発火した場合、論理状態が Stopped へ戻り外部へ例外付きで転送されることを検証します。
    /// </summary>
    [Fact]
    public void Pause_内部Stop中に例外付きPlaybackStoppedが発火した場合_Stoppedへ遷移し外部へ転送されること()
    {
        // Arrange
        var expectedException = new InvalidOperationException("Device invalidated during stop");
        using var inner = new FakeInnerWavePlayer(raiseNormalStopOnStop: false, exceptionOnStopEvent: expectedException);
        using var sut = new WasapiExclusiveWavePlayer(inner);
        var forwardedEvents = new List<StoppedEventArgs>();
        sut.PlaybackStopped += (_, args) => forwardedEvents.Add(args);

        sut.Play();

        // Act
        sut.Pause();

        // Assert
        Assert.Equal(NAudio.Wave.PlaybackState.Stopped, sut.PlaybackState);
        Assert.Single(forwardedEvents);
        Assert.Same(expectedException, forwardedEvents[0].Exception);
    }

    /// <summary>
    /// 再生中および一時停止中にデバイス抜去等の例外付き PlaybackStopped が発火した場合、論理状態が Stopped になり外部へ転送されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlaybackStopped_再生中または一時停止中に例外発火した場合_Stoppedへ遷移し外部へ転送されること(bool pauseBeforeException)
    {
        // Arrange
        using var inner = new FakeInnerWavePlayer(raiseNormalStopOnStop: true);
        using var sut = new WasapiExclusiveWavePlayer(inner);
        var forwardedEvents = new List<StoppedEventArgs>();
        sut.PlaybackStopped += (_, args) => forwardedEvents.Add(args);

        sut.Play();
        if (pauseBeforeException)
        {
            sut.Pause();
        }

        var expectedException = new InvalidOperationException("USB-DAC disconnected");

        // Act
        inner.RaisePlaybackStopped(expectedException);

        // Assert
        Assert.Equal(NAudio.Wave.PlaybackState.Stopped, sut.PlaybackState);
        Assert.Single(forwardedEvents);
        Assert.Same(expectedException, forwardedEvents[0].Exception);
    }

    /// <summary>
    /// 明示的 Stop を呼び出した場合、再生中・一時停止中のいずれからも Stopped へ遷移し、再生中からの明示停止イベントは外部へ転送されることを検証します。
    /// </summary>
    [Fact]
    public void Stop_明示的停止を呼び出した場合_Stoppedへ遷移し正常停止イベントが転送されること()
    {
        // Arrange
        using var inner = new FakeInnerWavePlayer(raiseNormalStopOnStop: true);
        using var sut = new WasapiExclusiveWavePlayer(inner);
        int stoppedEventCount = 0;
        sut.PlaybackStopped += (_, _) => Interlocked.Increment(ref stoppedEventCount);

        sut.Play();

        // Act: 再生中からの明示的 Stop
        sut.Stop();

        // Assert
        Assert.Equal(NAudio.Wave.PlaybackState.Stopped, sut.PlaybackState);
        Assert.Equal(1, inner.StopCallCount);
        Assert.Equal(1, stoppedEventCount);

        // Act: 一時停止中からの明示的 Stop
        sut.Play();
        sut.Pause();
        Assert.Equal(NAudio.Wave.PlaybackState.Paused, sut.PlaybackState);

        sut.Stop();

        // Assert
        Assert.Equal(NAudio.Wave.PlaybackState.Stopped, sut.PlaybackState);
        Assert.Equal(1, stoppedEventCount);
    }

    /// <summary>
    /// Stopped 時の Pause、二重 Pause、二重 Play が冪等に動作し不要な内部呼び出しを行わないことを検証します。
    /// </summary>
    [Fact]
    public void 冪等性_Stopped時Pauseと二重Pauseと二重Play_不要な内部呼び出しを行わないこと()
    {
        // Arrange
        using var inner = new FakeInnerWavePlayer(raiseNormalStopOnStop: true);
        using var sut = new WasapiExclusiveWavePlayer(inner);

        // Act & Assert: Stopped 時の Pause は no-op
        sut.Pause();
        Assert.Equal(NAudio.Wave.PlaybackState.Stopped, sut.PlaybackState);
        Assert.Equal(0, inner.StopCallCount);

        // Act & Assert: 二重 Play は 1 回のみ内部呼び出し
        sut.Play();
        sut.Play();
        Assert.Equal(NAudio.Wave.PlaybackState.Playing, sut.PlaybackState);
        Assert.Equal(1, inner.PlayCallCount);

        // Act & Assert: 二重 Pause は 1 回のみ内部 Stop を呼び出し
        sut.Pause();
        sut.Pause();
        Assert.Equal(NAudio.Wave.PlaybackState.Paused, sut.PlaybackState);
        Assert.Equal(1, inner.StopCallCount);
    }

    /// <summary>
    /// Dispose でイベント購読解除・内部停止および破棄が完了し、破棄後の各操作が安全に動作することを検証します。
    /// </summary>
    [Fact]
    public void Dispose_破棄実行および破棄後呼び出し_購読解除され安全に動作すること()
    {
        // Arrange
        using var inner = new FakeInnerWavePlayer(raiseNormalStopOnStop: true);
        var sut = new WasapiExclusiveWavePlayer(inner);
        int stoppedEventCount = 0;
        sut.PlaybackStopped += (_, _) => Interlocked.Increment(ref stoppedEventCount);

        sut.Play();
        Assert.True(inner.HasPlaybackStoppedSubscribers);

        // Act
        sut.Dispose();
        sut.Dispose();

        // Assert: 購読解除と 1 回のみの内部 Stop / Dispose
        Assert.False(inner.HasPlaybackStoppedSubscribers);
        Assert.Equal(1, inner.StopCallCount);
        Assert.Equal(1, inner.DisposeCallCount);
        Assert.Equal(NAudio.Wave.PlaybackState.Stopped, sut.PlaybackState);

        // Act: 破棄後に内部イベントや各種操作を呼び出しても安全であること
        inner.RaisePlaybackStopped(new InvalidOperationException("Late event after dispose"));
        sut.Play();
        sut.Pause();
        sut.Stop();

        // Assert
        Assert.Equal(0, stoppedEventCount);
        Assert.Equal(1, inner.PlayCallCount);
        Assert.Equal(1, inner.StopCallCount);
        Assert.Equal(NAudio.Wave.PlaybackState.Stopped, sut.PlaybackState);
        Assert.Throws<ObjectDisposedException>(() => sut.Init(new DummyWaveProvider()));
    }

    /// <summary>
    /// Pause 内の内部 Stop 実行中に別スレッド（実 WasapiOut の playThread 相当）から PlaybackStopped 発火および PlaybackState 参照が行われてもデッドロックしないことを検証します。
    /// </summary>
    [Fact]
    public void Pause_内部Stop中に別スレッドからPlaybackStopped発火と状態参照が競合してもデッドロックしないこと()
    {
        // Arrange
        FakeInnerWavePlayer? inner = null;
        WasapiExclusiveWavePlayer? sut = null;
        NAudio.Wave.PlaybackState observedStateOnWorker = NAudio.Wave.PlaybackState.Stopped;
        using var workerCompleted = new ManualResetEventSlim(false);

        inner = new FakeInnerWavePlayer(
            raiseNormalStopOnStop: false,
            onStopCallback: () =>
            {
                // WasapiOut.Stop() が playThread.Join() で待機中に、playThread 側から PlaybackStopped が発火する状況を再現
                var worker = Task.Run(() =>
                {
                    inner!.RaisePlaybackStopped(exception: null);
                    observedStateOnWorker = sut!.PlaybackState;
                    workerCompleted.Set();
                });

                Assert.True(workerCompleted.Wait(TimeSpan.FromSeconds(5)), "Pause 中の別スレッド PlaybackStopped 処理がデッドロックしました。");
                worker.GetAwaiter().GetResult();
            });

        sut = new WasapiExclusiveWavePlayer(inner);
        try
        {
            int stoppedEventCount = 0;
            sut.PlaybackStopped += (_, _) => Interlocked.Increment(ref stoppedEventCount);
            sut.Play();

            // Act
            sut.Pause();

            // Assert
            Assert.Equal(NAudio.Wave.PlaybackState.Paused, observedStateOnWorker);
            Assert.Equal(NAudio.Wave.PlaybackState.Paused, sut.PlaybackState);
            Assert.Equal(0, stoppedEventCount);
        }
        finally
        {
            sut.Dispose();
            inner.Dispose();
        }
    }

    /// <summary>
    /// Pause の内部 Stop 待機中に別スレッドから例外付き PlaybackStopped が発火しても、playThread 側で外部通知せず退避してデッドロックを回避し、Pause 完了直後に呼び出しスレッドへ転送されることを検証します。
    /// </summary>
    [Fact]
    public void Pause_内部Stop中に別スレッドから例外付きPlaybackStoppedが発火した場合_Pause完了後に呼び出しスレッドへ転送されること()
    {
        // Arrange
        var expectedException = new InvalidOperationException("Device lost during pause stop");
        int callerThreadId = Environment.CurrentManagedThreadId;
        int? handlerThreadId = null;
        int stoppedEventCountOnWorkerEnd = -1;
        var forwardedEvents = new List<StoppedEventArgs>();
        FakeInnerWavePlayer? inner = null;
        using var workerCompleted = new ManualResetEventSlim(false);

        inner = new FakeInnerWavePlayer(
            raiseNormalStopOnStop: false,
            onStopCallback: () =>
            {
                var worker = Task.Run(() =>
                {
                    inner!.RaisePlaybackStopped(expectedException);
                    stoppedEventCountOnWorkerEnd = forwardedEvents.Count;
                    workerCompleted.Set();
                });

                Assert.True(workerCompleted.Wait(TimeSpan.FromSeconds(5)), "Pause 中の別スレッド例外停止処理がデッドロックしました。");
                worker.GetAwaiter().GetResult();
            });

        using var sut = new WasapiExclusiveWavePlayer(inner);
        try
        {
            sut.PlaybackStopped += (_, args) =>
            {
                handlerThreadId = Environment.CurrentManagedThreadId;
                forwardedEvents.Add(args);
            };
            sut.Play();

            // Act
            sut.Pause();

            // Assert: playThread 完了時点ではまだ外部転送されず、Pause 完了後に呼び出しスレッド上で 1 回転送される
            Assert.Equal(0, stoppedEventCountOnWorkerEnd);
            Assert.Equal(NAudio.Wave.PlaybackState.Stopped, sut.PlaybackState);
            Assert.Single(forwardedEvents);
            Assert.Same(expectedException, forwardedEvents[0].Exception);
            Assert.Equal(callerThreadId, handlerThreadId);
        }
        finally
        {
            inner.Dispose();
        }
    }

    /// <summary>
    /// Pause 後の遅延正常停止イベントが Play の内部 Play 実行直前（内部状態がまだ Stopped のウィンドウ）に到着しても、Playing 状態を維持して誤転送せず、後続の正規 EOF は転送されることを検証します。
    /// </summary>
    [Fact]
    public void Play_Pause後の遅延正常停止イベントが内部Play完了直前に到着した場合_Playingを維持し誤転送しないこと()
    {
        // Arrange
        int playAttempt = 0;
        FakeInnerWavePlayer? inner = null;
        inner = new FakeInnerWavePlayer(
            raiseNormalStopOnStop: false,
            onBeforePlayCallback: () =>
            {
                if (Interlocked.Increment(ref playAttempt) == 2)
                {
                    // 2 回目の Play（一時停止からの再開）で内部状態が Playing に切り替わる直前に、旧 Pause 由来の遅延停止イベントが到着するレースを再現
                    inner!.RaisePlaybackStopped(exception: null, transitionToStopped: false);
                }
            });

        using var sut = new WasapiExclusiveWavePlayer(inner);
        try
        {
            var forwardedEvents = new List<StoppedEventArgs>();
            sut.PlaybackStopped += (_, args) => forwardedEvents.Add(args);

            sut.Play();
            sut.Pause();
            Assert.Equal(NAudio.Wave.PlaybackState.Paused, sut.PlaybackState);

            // Act: 再開（内部 Play 直前の遅延停止イベントを挟む）
            sut.Play();

            // Assert: Playing を維持し誤転送 0 回
            Assert.Equal(NAudio.Wave.PlaybackState.Playing, sut.PlaybackState);
            Assert.Empty(forwardedEvents);

            // Act: 再開完了後の正規 EOF による正常停止
            inner.RaisePlaybackStopped(exception: null);

            // Assert: 正規 EOF は抑止されず外部へ転送される
            Assert.Equal(NAudio.Wave.PlaybackState.Stopped, sut.PlaybackState);
            Assert.Single(forwardedEvents);
            Assert.Null(forwardedEvents[0].Exception);
        }
        finally
        {
            inner.Dispose();
        }
    }

    /// <summary>
    /// 未 Init 相当で内部 Play が例外をスローした場合、例外が伝播し論理状態が Stopped へロールバックされることを検証します。
    /// </summary>
    [Fact]
    public void Play_未Init相当で内部Playが例外送出した場合_Stoppedへロールバックすること()
    {
        // Arrange
        using var inner = new FakeInnerWavePlayer(
            raiseNormalStopOnStop: true,
            throwOnPlay: new InvalidOperationException("Must call Init first"));
        using var sut = new WasapiExclusiveWavePlayer(inner);

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => sut.Play());
        Assert.Equal(NAudio.Wave.PlaybackState.Stopped, sut.PlaybackState);
    }

    /// <summary>
    /// Pause 中に内部 Stop が例外をスローした場合、論理状態が Stopped へロールバックされ抑止フラグも解除されることを検証します。
    /// </summary>
    [Fact]
    public void Pause_内部Stopが例外送出した場合_Stoppedへロールバックし抑止フラグを解除すること()
    {
        // Arrange
        using var inner = new FakeInnerWavePlayer(
            raiseNormalStopOnStop: false,
            throwOnStop: new InvalidOperationException("Simulated hardware stop failure"));
        using var sut = new WasapiExclusiveWavePlayer(inner);
        int stoppedEventCount = 0;
        sut.PlaybackStopped += (_, _) => Interlocked.Increment(ref stoppedEventCount);

        sut.Play();

        // Act & Assert: 例外が伝播し論理状態が Stopped へ戻る
        Assert.Throws<InvalidOperationException>(() => sut.Pause());
        Assert.Equal(NAudio.Wave.PlaybackState.Stopped, sut.PlaybackState);

        // Assert: 抑止フラグが残っていないため後続の正常停止イベントは外部へ転送される
        inner.RaisePlaybackStopped(exception: null);
        Assert.Equal(1, stoppedEventCount);
    }
}
