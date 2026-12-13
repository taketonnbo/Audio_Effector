using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NLog;
using DomainPlaybackState = AudioEffector.Domain.Enums.PlaybackState;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// NAudioを利用して音声ファイルのデコード、DSPイコライザー処理、ボリューム制御、出力デバイス再生を行うエンジン具象クラス
/// </summary>
public class NAudioPlaybackEngine : IAudioEngine
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private readonly object _lock = new();
    private readonly object _outputTransitionLock = new();
    private readonly IAudioOutputFactory _outputFactory;
    private readonly float[] _equalizerBandGains = new float[EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Length];
    private IWavePlayer? _outputDevice;
    private AudioSampleStream? _audioFileReader;
    private BufferedAsyncSampleProvider? _readAheadBuffer;
    private EqualizerDsp? _equalizer;
    private VolumeSampleProvider? _volumeProvider;
    private SampleAggregator? _sampleAggregator;
    private PositionTrackingSampleProvider? _positionTracker;
    private long _totalDurationTicks;
    private long _loadRequestSequence;
    private int _endOfStreamReachedFlag;
    private float _currentVolume = 0.5f;
    private bool _equalizerEnabled = true;
    private float _equalizerPreampDb;
    private bool _equalizerLimiterEnabled;
    private bool _disposed;

    /// <summary>
    /// <see cref="NAudioPlaybackEngine"/> の新しいインスタンスを初期化します
    /// </summary>
    /// <param name="outputFactory">出力デバイス生成ファクトリ（未指定時は WASAPI 共有モード優先＋WaveOut フォールバックの既定実装を使用）</param>
    public NAudioPlaybackEngine(IAudioOutputFactory? outputFactory = null)
    {
        _outputFactory = outputFactory ?? AudioOutputFactory.Instance;
    }

    /// <summary>
    /// 現在の再生状態
    /// </summary>
    public DomainPlaybackState CurrentState
    {
        get
        {
            lock (_lock)
            {
                if (_outputDevice == null) return DomainPlaybackState.Stopped;
                return _outputDevice.PlaybackState switch
                {
                    NAudio.Wave.PlaybackState.Playing => DomainPlaybackState.Playing,
                    NAudio.Wave.PlaybackState.Paused => DomainPlaybackState.Paused,
                    _ => DomainPlaybackState.Stopped
                };
            }
        }
    }

    /// <summary>
    /// 現在の再生時間位置（ロックフリー参照）
    /// </summary>
    public TimeSpan CurrentPosition
    {
        get
        {
            var tracker = Volatile.Read(ref _positionTracker);
            return tracker != null ? tracker.CurrentTime : TimeSpan.Zero;
        }
    }

    /// <summary>
    /// 総再生時間（ロックフリー参照）
    /// </summary>
    public TimeSpan TotalDuration => TimeSpan.FromTicks(Interlocked.Read(ref _totalDurationTicks));

    /// <summary>
    /// 現在の音量設定値
    /// </summary>
    public float Volume => _currentVolume;

    /// <summary>
    /// FFT計算完了時に発生するイベント
    /// </summary>
    public event EventHandler<FftCalculatedEventArgs>? FftCalculated;

    /// <summary>
    /// 再生終了時に発生するイベント
    /// </summary>
    public event EventHandler? PlaybackEnded;

    /// <summary>
    /// トラックをロードして再生パイプラインを初期化します
    /// </summary>
    /// <param name="track">再生対象のトラック</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task LoadTrackAsync(Track track, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        long requestSequence = Interlocked.Increment(ref _loadRequestSequence);

        return Task.Run(() =>
        {
            if (!File.Exists(track.FilePath))
            {
                throw new FileNotFoundException($"音声ファイルが見つかりません: {track.FilePath}", track.FilePath);
            }

            AudioSampleStream? preparedAudioFile = null;
            BufferedAsyncSampleProvider? preparedReadAheadBuffer = null;
            IWavePlayer? preparedOutputDevice = null;
            try
            {
                preparedAudioFile = AudioStreamReaderFactory.Create(track.FilePath);
                var audioFileForSeek = preparedAudioFile;
                preparedReadAheadBuffer = new BufferedAsyncSampleProvider(
                    preparedAudioFile,
                    targetTime => audioFileForSeek.CurrentTime = targetTime);
                preparedReadAheadBuffer.Prime(cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();

                // DSP チェーンおよび出力デバイスをローカル変数上で構築・初期化し、成功後のみ所有権を移譲する
                var preparedEqualizer = new EqualizerDsp(preparedReadAheadBuffer, EqualizerPreset.STANDARD_10_BAND_FREQUENCIES);
                float initialVolume;
                lock (_lock)
                {
                    preparedEqualizer.SetAllGains(_equalizerBandGains);
                    preparedEqualizer.IsEnabled = _equalizerEnabled;
                    preparedEqualizer.SetPreampGain(_equalizerPreampDb);
                    preparedEqualizer.IsLimiterEnabled = _equalizerLimiterEnabled;
                    initialVolume = _currentVolume;
                }
                var preparedVolumeProvider = new VolumeSampleProvider(preparedEqualizer)
                {
                    Volume = VolumeCurve.ToLinearGain(initialVolume)
                };
                var preparedSampleAggregator = new SampleAggregator(preparedVolumeProvider, 1024);

                long totalTicks = preparedAudioFile.TotalTime.Ticks;
                var preparedPositionTracker = new PositionTrackingSampleProvider(preparedSampleAggregator, totalTicks);

                var endDetector = new EndOfStreamProvider(preparedPositionTracker);
                endDetector.EndOfStream += () => Interlocked.Exchange(ref _endOfStreamReachedFlag, 1);

                // 排他出力デバイスの自己競合（AUDCLNT_E_DEVICE_IN_USE: 0x8889000A）を防止するため、
                // 旧出力デバイスの先行解放・新規初期化・確定（または失敗時破棄）までを遷移ロックで直列化する
                lock (_outputTransitionLock)
                {
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        lock (_lock)
                        {
                            if (_disposed || Interlocked.Read(ref _loadRequestSequence) != requestSequence)
                            {
                                return;
                            }

                            CleanupCurrentPlayback();
                        }

                        cancellationToken.ThrowIfCancellationRequested();
                        if (Interlocked.Read(ref _loadRequestSequence) != requestSequence)
                        {
                            return;
                        }

                        AudioOutputCreationResult outputResult = _outputFactory.CreateAndInitOutputDevice(
                            endDetector,
                            AudioOutputFactory.DefaultOutputLatencyMs);
                        preparedOutputDevice = outputResult.OutputDevice;
                        preparedOutputDevice.PlaybackStopped += OnOutputDevicePlaybackStopped;

                        cancellationToken.ThrowIfCancellationRequested();

                        lock (_lock)
                        {
                            if (_disposed || Interlocked.Read(ref _loadRequestSequence) != requestSequence)
                            {
                                return;
                            }

                            CleanupCurrentPlayback();

                            preparedEqualizer.SetAllGains(_equalizerBandGains);
                            preparedEqualizer.IsEnabled = _equalizerEnabled;
                            preparedEqualizer.SetPreampGain(_equalizerPreampDb);
                            preparedEqualizer.IsLimiterEnabled = _equalizerLimiterEnabled;
                            preparedVolumeProvider.Volume = VolumeCurve.ToLinearGain(_currentVolume);

                            _audioFileReader = preparedAudioFile;
                            preparedAudioFile = null;
                            _readAheadBuffer = preparedReadAheadBuffer;
                            preparedReadAheadBuffer = null;
                            Volatile.Write(ref _equalizer, preparedEqualizer);
                            _volumeProvider = preparedVolumeProvider;
                            preparedSampleAggregator.FftCalculated += OnSampleAggregatorFftCalculated;
                            Volatile.Write(ref _sampleAggregator, preparedSampleAggregator);
                            Volatile.Write(ref _positionTracker, preparedPositionTracker);
                            Interlocked.Exchange(ref _totalDurationTicks, totalTicks);
                            Interlocked.Exchange(ref _endOfStreamReachedFlag, 0);
                            Volatile.Write(ref _outputDevice, preparedOutputDevice);
                            preparedOutputDevice = null;
                        }
                    }
                    finally
                    {
                        DisposePreparedResources(preparedOutputDevice, preparedReadAheadBuffer, preparedAudioFile);
                        preparedOutputDevice = null;
                        preparedReadAheadBuffer = null;
                        preparedAudioFile = null;
                    }
                }
            }
            finally
            {
                DisposePreparedResources(preparedOutputDevice, preparedReadAheadBuffer, preparedAudioFile);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// 音声の再生を開始します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task PlayAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            lock (_lock)
            {
                _outputDevice?.Play();
            }
        }, cancellationToken);
    }

    /// <summary>
    /// 音声の再生を一時停止します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task PauseAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            lock (_lock)
            {
                _outputDevice?.Pause();
            }
        }, cancellationToken);
    }

    /// <summary>
    /// 音声の再生を停止し、位置を先頭に戻します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            lock (_lock)
            {
                _outputDevice?.Stop();
                if (_audioFileReader != null)
                {
                    Interlocked.Exchange(ref _endOfStreamReachedFlag, 0);
                    if (_readAheadBuffer != null)
                    {
                        _readAheadBuffer.Seek(TimeSpan.Zero);
                    }
                    else
                    {
                        _audioFileReader.Position = 0;
                    }
                    Volatile.Read(ref _positionTracker)?.ResetPosition(0L);
                }
            }
        }, cancellationToken);
    }

    /// <summary>
    /// 指定された時間位置へシークします
    /// </summary>
    /// <param name="position">シーク先時間位置</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            lock (_lock)
            {
                if (_audioFileReader != null)
                {
                    var target = position < TimeSpan.Zero ? TimeSpan.Zero : position;
                    target = target > _audioFileReader.TotalTime ? _audioFileReader.TotalTime : target;
                    Interlocked.Exchange(ref _endOfStreamReachedFlag, 0);
                    if (_readAheadBuffer != null)
                    {
                        _readAheadBuffer.Seek(target);
                    }
                    else
                    {
                        _audioFileReader.CurrentTime = target;
                    }
                    Volatile.Read(ref _positionTracker)?.ResetPosition(target.Ticks);
                }
            }
        }, cancellationToken);
    }

    /// <summary>
    /// 音量を設定します
    /// </summary>
    /// <param name="volume">音量値（0.0〜1.0）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task SetVolumeAsync(float volume, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            lock (_lock)
            {
                _currentVolume = float.IsNaN(volume) ? 0.0f : Math.Clamp(volume, 0.0f, 1.0f);
                if (_volumeProvider != null)
                {
                    _volumeProvider.Volume = VolumeCurve.ToLinearGain(_currentVolume);
                }
            }
        }, cancellationToken);
    }

    /// <summary>
    /// イコライザーの特定バンドのゲインを設定します
    /// </summary>
    /// <param name="bandIndex">バンドインデックス（0〜9）</param>
    /// <param name="gainDb">ゲイン値（dB）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task SetEqualizerBandGainAsync(int bandIndex, float gainDb, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            lock (_lock)
            {
                if (bandIndex >= 0 && bandIndex < _equalizerBandGains.Length && float.IsFinite(gainDb))
                {
                    _equalizerBandGains[bandIndex] = gainDb;
                }

                _equalizer?.SetBandGain(bandIndex, gainDb);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// 10バンドすべてのイコライザーゲインを一括設定します
    /// </summary>
    /// <param name="gainsDb">ゲイン配列</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task SetEqualizerAllGainsAsync(float[] gainsDb, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gainsDb);

        return Task.Run(() =>
        {
            lock (_lock)
            {
                int count = Math.Min(_equalizerBandGains.Length, gainsDb.Length);
                for (int i = 0; i < count; i++)
                {
                    if (float.IsFinite(gainsDb[i]))
                    {
                        _equalizerBandGains[i] = gainsDb[i];
                    }
                }

                _equalizer?.SetAllGains(gainsDb);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// イコライザーの有効／バイパス状態を設定します
    /// </summary>
    /// <param name="enabled">有効にする場合は <see langword="true"/>、バイパスする場合は <see langword="false"/></param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task SetEqualizerEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            lock (_lock)
            {
                _equalizerEnabled = enabled;
                if (_equalizer != null)
                {
                    _equalizer.IsEnabled = enabled;
                }
            }
        }, cancellationToken);
    }

    /// <summary>
    /// イコライザーのプリアンプゲイン（-12.0dB〜+12.0dB）を設定します
    /// </summary>
    /// <param name="preampDb">プリアンプゲイン（dB）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task SetEqualizerPreampAsync(float preampDb, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            lock (_lock)
            {
                if (float.IsFinite(preampDb))
                {
                    _equalizerPreampDb = Math.Clamp(preampDb, EqualizerDsp.MIN_PREAMP_DB, EqualizerDsp.MAX_PREAMP_DB);
                }

                _equalizer?.SetPreampGain(_equalizerPreampDb);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// イコライザー出力のソフトリミッター有効／無効を設定します
    /// </summary>
    /// <param name="enabled">有効にする場合は <see langword="true"/></param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task SetEqualizerLimiterEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            lock (_lock)
            {
                _equalizerLimiterEnabled = enabled;
                if (_equalizer != null)
                {
                    _equalizer.IsLimiterEnabled = enabled;
                }
            }
        }, cancellationToken);
    }

    /// <summary>
    /// イコライザー処理後の最新出力ピークレベル（リニア最大絶対振幅）を取得します
    /// </summary>
    /// <returns>ピークレベル（未再生時は 0.0f）</returns>
    public float GetEqualizerPeakLevel()
    {
        var eq = Volatile.Read(ref _equalizer);
        return eq != null ? eq.ConsumePeakLevel() : 0.0f;
    }

    private void OnSampleAggregatorFftCalculated(object? sender, FftCalculatedEventArgs e)
    {
        FftCalculated?.Invoke(this, e);
    }

    private void OnOutputDevicePlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (!ReferenceEquals(sender, Volatile.Read(ref _outputDevice)))
        {
            return;
        }

        if (e.Exception != null)
        {
            Logger.Warn(e.Exception, "NAudioPlaybackEngine の出力デバイスが例外により停止しました。非同期でクリーンアップします。");
            _ = Task.Run(() =>
            {
                lock (_outputTransitionLock)
                {
                    lock (_lock)
                    {
                        if (ReferenceEquals(sender, _outputDevice))
                        {
                            CleanupCurrentPlayback();
                        }
                    }
                }
            });
            return;
        }

        // EndOfStreamProvider または残余ドレイン完了時のみ PlaybackEnded を発火する
        if (Volatile.Read(ref _endOfStreamReachedFlag) != 0 || (_readAheadBuffer?.IsDrainedToEnd ?? false))
        {
            PlaybackEnded?.Invoke(this, EventArgs.Empty);
        }
    }

    private void DisposePreparedResources(
        IWavePlayer? preparedOutputDevice,
        BufferedAsyncSampleProvider? preparedReadAheadBuffer,
        AudioSampleStream? preparedAudioFile)
    {
        if (preparedOutputDevice != null)
        {
            preparedOutputDevice.PlaybackStopped -= OnOutputDevicePlaybackStopped;
            try
            {
                preparedOutputDevice.Stop();
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "準備中出力デバイスの停止中に例外が発生しましたが、破棄処理を継続します。");
            }

            try
            {
                preparedOutputDevice.Dispose();
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "準備中出力デバイスの破棄中に例外が発生しましたが、後続リソースの解放を継続します。");
            }
        }

        if (preparedReadAheadBuffer != null)
        {
            try
            {
                preparedReadAheadBuffer.Dispose();
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "準備中先読みバッファの破棄中に例外が発生しましたが、後続リソースの解放を継続します。");
            }
        }

        if (preparedAudioFile != null)
        {
            try
            {
                preparedAudioFile.Dispose();
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "準備中音声ファイルリーダーの破棄中に例外が発生しました。");
            }
        }
    }

    private void CleanupCurrentPlayback()
    {
        var aggregator = Volatile.Read(ref _sampleAggregator);
        if (aggregator != null)
        {
            aggregator.FftCalculated -= OnSampleAggregatorFftCalculated;
            Volatile.Write(ref _sampleAggregator, null);
        }

        IWavePlayer? device = _outputDevice;
        Volatile.Write(ref _outputDevice, null);
        if (device != null)
        {
            device.PlaybackStopped -= OnOutputDevicePlaybackStopped;
            try
            {
                device.Stop();
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "出力デバイスの停止中に例外が発生しましたが、破棄処理を継続します。");
            }

            try
            {
                device.Dispose();
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "出力デバイスの破棄中に例外が発生しましたが、後続リソースの解放を継続します。");
            }
        }

        if (_readAheadBuffer != null)
        {
            var buffer = _readAheadBuffer;
            _readAheadBuffer = null;
            try
            {
                buffer.Dispose();
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "先読みバッファの破棄中に例外が発生しましたが、後続リソースの解放を継続します。");
            }
        }

        if (_audioFileReader != null)
        {
            var reader = _audioFileReader;
            _audioFileReader = null;
            try
            {
                reader.Dispose();
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "音声ファイルリーダーの破棄中に例外が発生しました。");
            }
        }

        Volatile.Write(ref _equalizer, null);
        _volumeProvider = null;
        Volatile.Write(ref _positionTracker, null);
        Interlocked.Exchange(ref _totalDurationTicks, 0L);
        Interlocked.Exchange(ref _endOfStreamReachedFlag, 0);
    }

    /// <summary>
    /// 最新の再生ステレオ波形（L/R）スナップショットをオンデマンドでコピーします（ゼロアロケーション）
    /// </summary>
    /// <param name="leftDest">左チャネル波形の書き込み先バッファ</param>
    /// <param name="rightDest">右チャネル波形の書き込み先バッファ</param>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <returns>コピーに成功した場合は <see langword="true"/></returns>
    public bool TryGetLatestStereoSamples(Span<float> leftDest, Span<float> rightDest, out int sampleRate)
    {
        var aggregator = Volatile.Read(ref _sampleAggregator);
        if (aggregator is null)
        {
            sampleRate = 0;
            return false;
        }

        return aggregator.TryCopyLatestStereoSamples(leftDest, rightDest, out sampleRate);
    }

    /// <summary>
    /// 最新の再生ステレオ波形スナップショットからオンデマンドでMid/SideそれぞれのFFT振幅を計算します（ゼロアロケーション）
    /// </summary>
    /// <param name="midDest">Mid成分のFFT振幅書き込み先バッファ</param>
    /// <param name="sideDest">Side成分のFFT振幅書き込み先バッファ</param>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <returns>算出に成功した場合は <see langword="true"/></returns>
    public bool TryGetLatestMidSideFftMagnitudes(Span<double> midDest, Span<double> sideDest, out int sampleRate)
    {
        var aggregator = Volatile.Read(ref _sampleAggregator);
        if (aggregator is null)
        {
            sampleRate = 0;
            return false;
        }

        return aggregator.TryCalculateMidSideFftMagnitudes(midDest, sideDest, out sampleRate);
    }

    /// <summary>
    /// リソースを破棄します
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// アンマネージ/マネージドリソースの破棄処理を行います
    /// </summary>
    /// <param name="disposing">明示的な破棄かどうか</param>
    protected virtual void Dispose(bool disposing)
    {
        if (_disposed) return;

        if (disposing)
        {
            lock (_lock)
            {
                _disposed = true;
                CleanupCurrentPlayback();
            }
        }
        else
        {
            _disposed = true;
        }
    }
}
