using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Audio;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Audio;

/// <summary>
/// NAudioPlaybackEngine の出力デバイス先行解放・連続ロード・競合制御および異常系リソース解放を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class NAudioPlaybackEngineTests : IDisposable
{
    private readonly string _tempWavPath;

    public NAudioPlaybackEngineTests()
    {
        string path = Path.Combine(Path.GetTempPath(), $"NAudioPlaybackEngineTest_{Guid.NewGuid():N}.wav");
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
        if (File.Exists(_tempWavPath))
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

    private sealed class SingleOccupancyOutputFactory : IAudioOutputFactory
    {
        private const int AudclntEDeviceInUse = unchecked((int)0x8889000A);
        private readonly object _stateLock = new();
        private readonly List<TrackingWavePlayer> _createdPlayers = [];
        private readonly Action<int>? _onBeforeInit;
        private readonly Func<int, bool>? _shouldFailInit;
        private int _createSequence;
        private int _activeCount;
        private int _maxConcurrentActiveCount;

        public SingleOccupancyOutputFactory(
            Action<int>? onBeforeInit = null,
            Func<int, bool>? shouldFailInit = null)
        {
            _onBeforeInit = onBeforeInit;
            _shouldFailInit = shouldFailInit;
        }

        public int ActiveCount
        {
            get { lock (_stateLock) { return _activeCount; } }
        }

        public int MaxConcurrentActiveCount
        {
            get { lock (_stateLock) { return _maxConcurrentActiveCount; } }
        }

        public TrackingWavePlayer[] GetPlayersSnapshot()
        {
            lock (_stateLock)
            {
                return _createdPlayers.ToArray();
            }
        }

        public AudioOutputCreationResult CreateAndInitOutputDevice(ISampleProvider sourceProvider, int latencyMs)
        {
            return CreateAndInitOutputDevice(sourceProvider, latencyMs, AudioOutputMode.WasapiExclusive);
        }

        public AudioOutputCreationResult CreateAndInitOutputDevice(
            ISampleProvider sourceProvider,
            int latencyMs,
            AudioOutputMode outputMode)
        {
            int sequence = Interlocked.Increment(ref _createSequence);
            _onBeforeInit?.Invoke(sequence);

            TrackingWavePlayer? player = null;
            player = new TrackingWavePlayer(
                onInit: () =>
                {
                    if (_shouldFailInit?.Invoke(sequence) == true)
                    {
                        throw new InvalidOperationException($"Simulated init failure #{sequence}");
                    }

                    lock (_stateLock)
                    {
                        if (_activeCount > 0)
                        {
                            throw Marshal.GetExceptionForHR(AudclntEDeviceInUse)!;
                        }

                        _activeCount++;
                        if (_activeCount > _maxConcurrentActiveCount)
                        {
                            _maxConcurrentActiveCount = _activeCount;
                        }

                        player!.MarkAcquired();
                    }
                },
                onDispose: () =>
                {
                    lock (_stateLock)
                    {
                        if (player!.TryRelease())
                        {
                            _activeCount--;
                        }
                    }
                });

            lock (_stateLock)
            {
                _createdPlayers.Add(player);
            }

            try
            {
                player.Init(sourceProvider.ToWaveProvider());
            }
            catch
            {
                player.Dispose();
                throw;
            }

            return new AudioOutputCreationResult(
                player,
                AudioOutputBackend.WasapiExclusiveEventSync,
                IsFallback: false);
        }
    }

    private sealed class TrackingWavePlayer : IWavePlayer
    {
        private readonly Action _onInit;
        private readonly Action _onDispose;
        private bool _acquired;
        private volatile bool _stopped;
        private volatile bool _stoppedBeforeDispose;
        private volatile bool _disposed;

        public TrackingWavePlayer(Action onInit, Action onDispose)
        {
            _onInit = onInit;
            _onDispose = onDispose;
        }

        public float Volume { get; set; } = 1.0f;

        public NAudio.Wave.PlaybackState PlaybackState { get; private set; } = NAudio.Wave.PlaybackState.Stopped;

        public WaveFormat OutputWaveFormat { get; private set; } = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

        public bool Disposed => _disposed;

        public bool StoppedBeforeDispose => _stoppedBeforeDispose;

        public event EventHandler<StoppedEventArgs>? PlaybackStopped;

        public void MarkAcquired()
        {
            _acquired = true;
        }

        public bool TryRelease()
        {
            if (!_acquired)
            {
                return false;
            }

            _acquired = false;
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
    /// 排他単一占有モック下で再生中および一時停止中から LoadTrackAsync を連続実行しても 0x8889000A の自己競合を起こさず、
    /// 旧出力デバイスの停止・破棄後に新デバイスへ切り替わり、旧デバイスの遅延 PlaybackStopped でも誤終了しないことを検証します。
    /// </summary>
    [Fact]
    public async Task LoadTrackAsync_排他単一占有モック下で連続ロード時_自己競合せず旧デバイス解放後に切り替わること()
    {
        // Arrange
        var factory = new SingleOccupancyOutputFactory();
        using var sut = new NAudioPlaybackEngine(factory);
        var track1 = CreateTestTrack("Engine Track 1");
        var track2 = CreateTestTrack("Engine Track 2");
        var track3 = CreateTestTrack("Engine Track 3");

        int playbackEndedCount = 0;
        sut.PlaybackEnded += (_, _) => Interlocked.Increment(ref playbackEndedCount);

        // Act
        await sut.LoadTrackAsync(track1);
        await sut.PlayAsync();
        TrackingWavePlayer firstPlayer = factory.GetPlayersSnapshot()[0];

        // 再生中からの連続ロード
        await sut.LoadTrackAsync(track2);
        await sut.PlayAsync();
        await sut.PauseAsync();
        Assert.Equal(AudioEffector.Domain.Enums.PlaybackState.Paused, sut.CurrentState);

        // 一時停止中からの連続ロード
        await sut.LoadTrackAsync(track3);
        await sut.PlayAsync();

        // 旧デバイスの遅延停止イベントを発火しても現在曲へ影響しないこと
        firstPlayer.RaisePlaybackStopped(null);

        // Assert
        Assert.Equal(AudioEffector.Domain.Enums.PlaybackState.Playing, sut.CurrentState);
        Assert.Equal(1, factory.MaxConcurrentActiveCount);
        Assert.Equal(1, factory.ActiveCount);
        Assert.Equal(0, playbackEndedCount);

        TrackingWavePlayer[] players = factory.GetPlayersSnapshot();
        Assert.Equal(3, players.Length);
        Assert.True(players[0].StoppedBeforeDispose);
        Assert.True(players[0].Disposed);
        Assert.True(players[1].StoppedBeforeDispose);
        Assert.True(players[1].Disposed);
        Assert.False(players[2].Disposed);
    }

    /// <summary>
    /// 排他単一占有モック下で LoadTrackAsync が同時競合した場合でも自己競合 0x8889000A を起こさず、
    /// 追い越された出力デバイスがリークせずに最新要求のデバイスのみがアクティブになることを検証します。
    /// </summary>
    [Fact]
    public async Task LoadTrackAsync_排他単一占有モック下で同時ロード競合時_自己競合やリークなく最新要求が確定すること()
    {
        // Arrange
        using var secondInitEntered = new ManualResetEventSlim(false);
        using var releaseSecondInit = new ManualResetEventSlim(false);

        var factory = new SingleOccupancyOutputFactory(
            onBeforeInit: sequence =>
            {
                if (sequence == 2)
                {
                    secondInitEntered.Set();
                    Assert.True(releaseSecondInit.Wait(TimeSpan.FromSeconds(5)));
                }
            });

        using var sut = new NAudioPlaybackEngine(factory);
        var track1 = CreateTestTrack("Concurrent Track 1");
        var track2 = CreateTestTrack("Concurrent Track 2");
        var track3 = CreateTestTrack("Concurrent Track 3");

        await sut.LoadTrackAsync(track1);
        await sut.PlayAsync();
        TrackingWavePlayer firstPlayer = factory.GetPlayersSnapshot()[0];

        // Act: 2 曲目の出力初期化中に 3 曲目の LoadTrackAsync を並行発行する
        Task load2Task = sut.LoadTrackAsync(track2);
        Assert.True(secondInitEntered.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(firstPlayer.Disposed);
        Assert.Equal(0, factory.ActiveCount);

        Task load3Task = sut.LoadTrackAsync(track3);
        releaseSecondInit.Set();

        await Task.WhenAll(load2Task, load3Task);
        await sut.PlayAsync();

        // Assert
        Assert.Equal(AudioEffector.Domain.Enums.PlaybackState.Playing, sut.CurrentState);
        Assert.Equal(1, factory.MaxConcurrentActiveCount);
        Assert.Equal(1, factory.ActiveCount);

        TrackingWavePlayer[] players = factory.GetPlayersSnapshot();
        Assert.Equal(3, players.Length);
        Assert.True(players[0].Disposed);
        Assert.True(players[1].Disposed);
        Assert.False(players[2].Disposed);
    }

    /// <summary>
    /// LoadTrackAsync で新曲の出力デバイス初期化が失敗した場合、旧出力デバイスが解放済みでリソースリークせず
    /// Stopped 状態へ整合し、後続の LoadTrackAsync が正常に完了することを検証します。
    /// </summary>
    [Fact]
    public async Task LoadTrackAsync_新曲出力初期化失敗時_リソースリークせずStopped状態となり再ロードできること()
    {
        // Arrange
        var factory = new SingleOccupancyOutputFactory(shouldFailInit: sequence => sequence == 2);
        using var sut = new NAudioPlaybackEngine(factory);
        var track1 = CreateTestTrack("Failure Recovery Track 1");
        var track2 = CreateTestTrack("Failure Track 2");
        var track3 = CreateTestTrack("Failure Recovery Track 3");

        await sut.LoadTrackAsync(track1);
        await sut.PlayAsync();
        Assert.Equal(AudioEffector.Domain.Enums.PlaybackState.Playing, sut.CurrentState);

        // Act 1: 2 曲目の出力初期化で例外発生
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.LoadTrackAsync(track2));

        // Assert 1: 旧・新ともに未破棄デバイスが残らず Stopped 状態
        Assert.Equal(AudioEffector.Domain.Enums.PlaybackState.Stopped, sut.CurrentState);
        Assert.Equal(0, factory.ActiveCount);
        Assert.All(factory.GetPlayersSnapshot(), p => Assert.True(p.Disposed));

        // Act 2: 3 曲目をロードして正常復旧できる
        await sut.LoadTrackAsync(track3);
        await sut.PlayAsync();

        // Assert 2
        Assert.Equal(AudioEffector.Domain.Enums.PlaybackState.Playing, sut.CurrentState);
        Assert.Equal(1, factory.ActiveCount);
        Assert.Equal(1, factory.MaxConcurrentActiveCount);
    }

    /// <summary>
    /// NAudioPlaybackEngine の LoadTrackAsync および SetVolumeAsync において、Volume プロパティは UI 音量値（0.0〜1.0）を維持しつつ、
    /// 内部の _volumeProvider.Volume へ対数カーブ変換後の実効ゲインが適用されることを検証します。
    /// </summary>
    [Fact]
    public async Task SetVolumeAsyncとLoadTrackAsync_音量設定とロード時_UI音量を維持しつつ出力ゲインへ対数カーブを適用する()
    {
        // Arrange
        var factory = new SingleOccupancyOutputFactory();
        using var sut = new NAudioPlaybackEngine(factory);
        var track = CreateTestTrack("Logarithmic Volume Engine Track");
        FieldInfo? volumeProviderField = typeof(NAudioPlaybackEngine).GetField("_volumeProvider", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(volumeProviderField);

        // Act & Assert 1: ロード前から既定音量（0.5f）でロードすると対数ゲインが設定される
        await sut.LoadTrackAsync(track);
        var volumeProvider = Assert.IsType<VolumeSampleProvider>(volumeProviderField.GetValue(sut));
        Assert.Equal(0.5f, sut.Volume);
        Assert.Equal(VolumeCurve.ToLinearGain(0.5f), volumeProvider.Volume);

        // Act & Assert 2: 5% 小音量へ変更すると対数ゲインへ更新され、UI 音量は 0.05f のまま
        await sut.SetVolumeAsync(0.05f);
        Assert.Equal(0.05f, sut.Volume);
        Assert.Equal(VolumeCurve.ToLinearGain(0.05f), volumeProvider.Volume);

        // Act & Assert 3: 100% で厳密に 1.0f、0% および NaN で厳密に 0.0f
        await sut.SetVolumeAsync(1.0f);
        Assert.Equal(1.0f, sut.Volume);
        Assert.Equal(1.0f, volumeProvider.Volume);

        await sut.SetVolumeAsync(0.0f);
        Assert.Equal(0.0f, sut.Volume);
        Assert.Equal(0.0f, volumeProvider.Volume);

        await sut.SetVolumeAsync(float.NaN);
        Assert.Equal(0.0f, sut.Volume);
        Assert.Equal(0.0f, volumeProvider.Volume);

        // Act & Assert 4: 再ロード時も現在の UI 音量に対する対数ゲインが引き継がれる
        await sut.SetVolumeAsync(0.1f);
        await sut.LoadTrackAsync(track);
        var reloadedVolumeProvider = Assert.IsType<VolumeSampleProvider>(volumeProviderField.GetValue(sut));
        Assert.Equal(0.1f, sut.Volume);
        Assert.Equal(VolumeCurve.ToLinearGain(0.1f), reloadedVolumeProvider.Volume);
    }

    private Track CreateTestTrack(string title)
    {
        return new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(_tempWavPath),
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
