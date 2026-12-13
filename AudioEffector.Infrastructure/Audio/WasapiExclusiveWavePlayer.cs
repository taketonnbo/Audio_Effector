using System;
using NAudio.Wave;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// WASAPI 排他モード（<see cref="WasapiOut"/>）の一時停止時に発生するハードウェア DMA バッファのループ再生を防止する
/// <see cref="IWavePlayer"/> ラッパー
/// </summary>
/// <remarks>
/// NAudio の <see cref="WasapiOut.Pause"/> は内部状態のみを <see cref="PlaybackState.Paused"/> へ切り替え
/// Core Audio の <c>IAudioClient::Stop</c> を呼び出さないため、排他モードでは DMA リングバッファ内の直前フレームが繰り返し再生されます。
/// 本ラッパーは <see cref="Pause"/> 時に内部デバイスの <see cref="IWavePlayer.Stop"/> を呼び出してハードウェア出力を完全停止・リセットし、
/// 意図的停止に伴う正常 <see cref="PlaybackStopped"/> イベントのみを抑止しつつ論理状態 <see cref="PlaybackState.Paused"/> を維持します。
/// </remarks>
public sealed class WasapiExclusiveWavePlayer : IWavePlayer
{
    private readonly object _operationLock = new();
    private readonly object _stateLock = new();
    private readonly IWavePlayer _innerPlayer;
    private PlaybackState _logicalState;
    private bool _suppressPauseStop;
    private bool _isPauseStopping;
    private StoppedEventArgs? _deferredPauseExceptionArgs;
    private bool _disposed;

    /// <summary>
    /// 指定された排他出力デバイスをラップする <see cref="WasapiExclusiveWavePlayer"/> の新しいインスタンスを初期化します
    /// </summary>
    /// <param name="innerPlayer">ラップ対象の排他出力 <see cref="IWavePlayer"/> インスタンス</param>
    /// <exception cref="ArgumentNullException"><paramref name="innerPlayer"/> が <see langword="null"/> の場合</exception>
    public WasapiExclusiveWavePlayer(IWavePlayer innerPlayer)
    {
        _innerPlayer = innerPlayer ?? throw new ArgumentNullException(nameof(innerPlayer));
        _logicalState = innerPlayer.PlaybackState;
        _innerPlayer.PlaybackStopped += OnInnerPlaybackStopped;
    }

    /// <summary>
    /// ラップ対象の内部出力デバイス（単体テスト検証用）
    /// </summary>
    internal IWavePlayer InnerPlayer => _innerPlayer;

    /// <summary>
    /// 再生が停止した際に発生するイベント（一時停止に伴う内部正常停止は抑止し、例外停止や完奏・明示停止を転送します）
    /// </summary>
    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    /// <summary>
    /// 出力デバイスの音量を取得または設定します
    /// </summary>
    public float Volume
    {
        get => _innerPlayer.Volume;
        set => _innerPlayer.Volume = value;
    }

    /// <summary>
    /// ラッパーが管理する現在の論理再生状態を取得します
    /// </summary>
    public PlaybackState PlaybackState
    {
        get
        {
            lock (_stateLock)
            {
                return _disposed ? PlaybackState.Stopped : _logicalState;
            }
        }
    }

    /// <summary>
    /// 内部出力デバイスの出力フォーマットを取得します
    /// </summary>
    public WaveFormat OutputWaveFormat => _innerPlayer.OutputWaveFormat;

    /// <summary>
    /// 指定されたウェーブプロバイダーで内部出力デバイスを初期化します
    /// </summary>
    /// <param name="waveProvider">再生ソースとなるウェーブプロバイダー</param>
    /// <exception cref="ArgumentNullException"><paramref name="waveProvider"/> が <see langword="null"/> の場合</exception>
    /// <exception cref="ObjectDisposedException">破棄済みのインスタンスに対して呼び出された場合</exception>
    public void Init(IWaveProvider waveProvider)
    {
        ArgumentNullException.ThrowIfNull(waveProvider);

        lock (_operationLock)
        {
            lock (_stateLock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
            }

            _innerPlayer.Init(waveProvider);

            lock (_stateLock)
            {
                if (!_disposed)
                {
                    _logicalState = PlaybackState.Stopped;
                    _suppressPauseStop = false;
                }
            }
        }
    }

    /// <summary>
    /// 再生を開始または一時停止状態から再開します（すでに再生中または破棄済みの場合は何も行いません）
    /// </summary>
    public void Play()
    {
        lock (_operationLock)
        {
            lock (_stateLock)
            {
                if (_disposed || _logicalState == PlaybackState.Playing)
                {
                    return;
                }

                _logicalState = PlaybackState.Playing;
            }

            try
            {
                _innerPlayer.Play();
            }
            catch
            {
                lock (_stateLock)
                {
                    if (!_disposed && _logicalState == PlaybackState.Playing)
                    {
                        _logicalState = _innerPlayer.PlaybackState == PlaybackState.Playing
                            ? PlaybackState.Playing
                            : PlaybackState.Stopped;
                    }
                }

                throw;
            }
            finally
            {
                lock (_stateLock)
                {
                    if (!_disposed)
                    {
                        _suppressPauseStop = false;
                    }
                }
            }
        }
    }

    /// <summary>
    /// 再生を一時停止します（内部デバイスの停止・リセットによりハードウェア DMA ループを防止し、論理状態を一時停止として維持します）
    /// </summary>
    public void Pause()
    {
        StoppedEventArgs? deferredExceptionArgs = null;

        try
        {
            lock (_operationLock)
            {
                lock (_stateLock)
                {
                    if (_disposed || _logicalState != PlaybackState.Playing)
                    {
                        return;
                    }

                    _logicalState = PlaybackState.Paused;
                    _suppressPauseStop = true;
                    _isPauseStopping = true;
                    _deferredPauseExceptionArgs = null;
                }

                try
                {
                    _innerPlayer.Stop();
                }
                catch
                {
                    lock (_stateLock)
                    {
                        if (!_disposed)
                        {
                            _suppressPauseStop = false;
                            _logicalState = PlaybackState.Stopped;
                        }
                    }

                    throw;
                }
                finally
                {
                    lock (_stateLock)
                    {
                        _isPauseStopping = false;
                        deferredExceptionArgs = _disposed ? null : _deferredPauseExceptionArgs;
                        _deferredPauseExceptionArgs = null;
                    }
                }
            }
        }
        finally
        {
            if (deferredExceptionArgs != null)
            {
                bool isDisposed;
                lock (_stateLock)
                {
                    isDisposed = _disposed;
                }

                if (!isDisposed)
                {
                    PlaybackStopped?.Invoke(this, deferredExceptionArgs);
                }
            }
        }
    }

    /// <summary>
    /// 再生を完全に停止します（破棄済みの場合は何も行いません）
    /// </summary>
    public void Stop()
    {
        lock (_operationLock)
        {
            lock (_stateLock)
            {
                if (_disposed)
                {
                    return;
                }

                _suppressPauseStop = false;
                _logicalState = PlaybackState.Stopped;
            }

            _innerPlayer.Stop();
        }
    }

    /// <summary>
    /// 内部出力デバイスのイベント購読を解除し、リソースを安全に破棄します
    /// </summary>
    public void Dispose()
    {
        bool shouldDispose = false;
        bool wasPlaying = false;

        lock (_operationLock)
        {
            lock (_stateLock)
            {
                if (!_disposed)
                {
                    wasPlaying = _logicalState == PlaybackState.Playing;
                    _disposed = true;
                    _suppressPauseStop = false;
                    _isPauseStopping = false;
                    _deferredPauseExceptionArgs = null;
                    _logicalState = PlaybackState.Stopped;
                    shouldDispose = true;
                }
            }

            if (!shouldDispose)
            {
                return;
            }

            _innerPlayer.PlaybackStopped -= OnInnerPlaybackStopped;

            if (wasPlaying)
            {
                try
                {
                    _innerPlayer.Stop();
                }
                catch
                {
                    // 破棄処理自体は確実に継続する
                }
            }

            _innerPlayer.Dispose();
        }
    }

    private void OnInnerPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        bool shouldForward;

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            if (e.Exception != null)
            {
                _suppressPauseStop = false;
                _logicalState = PlaybackState.Stopped;
                if (_isPauseStopping)
                {
                    // Pause() の内部 Stop()（playThread.Join()）待機中は playThread 上で外部通知を行わず退避し、
                    // 呼び出し側ロック（AudioService._lock 等）との循環待ちデッドロックを防止する
                    _deferredPauseExceptionArgs = e;
                    shouldForward = false;
                }
                else
                {
                    shouldForward = true;
                }
            }
            else if (_suppressPauseStop)
            {
                _suppressPauseStop = false;
                shouldForward = false;
            }
            else if (_logicalState == PlaybackState.Paused)
            {
                shouldForward = false;
            }
            else if (_logicalState == PlaybackState.Playing && _innerPlayer.PlaybackState == PlaybackState.Playing)
            {
                // 一時停止からの即時再開後に遅延到着した旧停止イベントは無視する
                shouldForward = false;
            }
            else
            {
                _logicalState = PlaybackState.Stopped;
                shouldForward = true;
            }
        }

        if (shouldForward)
        {
            PlaybackStopped?.Invoke(this, e);
        }
    }
}
