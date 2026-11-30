using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NLog;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// NAudio の <see cref="MMDeviceEnumerator"/> および <see cref="IMMNotificationClient"/> をラップし、
/// Windows 既定再生デバイスの取得および切替イベント通知を行うモニター実装
/// </summary>
public sealed class WasapiOutputDeviceMonitor : IAudioOutputDeviceMonitor, IMMNotificationClient
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private readonly object _sync = new();
    private MMDeviceEnumerator? _enumerator;
    private bool _callbackRegistered;
    private volatile bool _disposed;

    /// <inheritdoc/>
    public event EventHandler<AudioOutputDeviceInfo?>? DefaultOutputDeviceChanged;

    /// <summary>
    /// <see cref="WasapiOutputDeviceMonitor"/> の新しいインスタンスを初期化します
    /// </summary>
    public WasapiOutputDeviceMonitor()
    {
        try
        {
            _enumerator = new MMDeviceEnumerator();
            _enumerator.RegisterEndpointNotificationCallback(this);
            _callbackRegistered = true;
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "WASAPI 出力デバイス監視の初期化に失敗しました。デバイス切替通知は無効として継続します。");
            CleanupEnumerator();
        }
    }

    /// <inheritdoc/>
    public AudioOutputDeviceInfo? GetDefaultOutputDevice()
    {
        if (_disposed)
        {
            return null;
        }

        lock (_sync)
        {
            if (_disposed || _enumerator == null)
            {
                return null;
            }

            try
            {
                using MMDevice device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                return new AudioOutputDeviceInfo(device.ID, device.FriendlyName);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<AudioOutputDeviceInfo> GetActiveOutputDevices()
    {
        if (_disposed)
        {
            return [];
        }

        lock (_sync)
        {
            if (_disposed || _enumerator == null)
            {
                return [];
            }

            try
            {
                var result = new List<AudioOutputDeviceInfo>();
                MMDeviceCollection devices = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
                foreach (MMDevice device in devices)
                {
                    using (device)
                    {
                        result.Add(new AudioOutputDeviceInfo(device.ID, device.FriendlyName));
                    }
                }

                return result;
            }
            catch (Exception)
            {
                return [];
            }
        }
    }

    /// <inheritdoc/>
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (_disposed || flow != DataFlow.Render || role != Role.Multimedia)
        {
            return;
        }

        // COM 通知スレッド上で _sync ロックを取得すると Dispose() 内の Unregister と AB-BA デッドロックし得るため別スレッドへ逃がす
        _ = Task.Run(() =>
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                AudioOutputDeviceInfo? current = GetDefaultOutputDevice();
                if (!_disposed)
                {
                    DefaultOutputDeviceChanged?.Invoke(this, current);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "既定音声出力デバイスの変更通知処理中に例外が発生しました。");
            }
        });
    }

    /// <inheritdoc/>
    public void OnDeviceStateChanged(string deviceId, DeviceState newState)
    {
    }

    /// <inheritdoc/>
    public void OnDeviceAdded(string pwstrDeviceId)
    {
    }

    /// <inheritdoc/>
    public void OnDeviceRemoved(string deviceId)
    {
    }

    /// <inheritdoc/>
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
    {
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_sync)
        {
            CleanupEnumerator();
        }
    }

    private void CleanupEnumerator()
    {
        if (_enumerator != null)
        {
            if (_callbackRegistered)
            {
                try
                {
                    _enumerator.UnregisterEndpointNotificationCallback(this);
                }
                catch (Exception ex)
                {
                    Logger.Warn(ex, "WASAPI 出力デバイス監視コールバックの解除中に例外が発生しました。");
                }

                _callbackRegistered = false;
            }

            try
            {
                _enumerator.Dispose();
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "MMDeviceEnumerator の破棄中に例外が発生しました。");
            }

            _enumerator = null;
        }
    }
}
