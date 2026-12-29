using System;
using System.Collections.Generic;

namespace AudioEffector.Application.Common;

/// <summary>
/// 現在の既定音声出力デバイスの取得およびデバイス切替検知を提供する抽象インターフェース
/// </summary>
public interface IAudioOutputDeviceMonitor : IDisposable
{
    /// <summary>
    /// Windows の既定音声出力デバイスが切り替わった際に発生するイベント
    /// </summary>
    event EventHandler<AudioOutputDeviceInfo?>? DefaultOutputDeviceChanged;

    /// <summary>
    /// 現在の既定音声出力デバイス情報を取得します（未検出時は null）
    /// </summary>
    /// <returns>既定出力デバイス情報</returns>
    AudioOutputDeviceInfo? GetDefaultOutputDevice();

    /// <summary>
    /// 現在アクティブな音声出力デバイス一覧を取得します
    /// </summary>
    /// <returns>アクティブ出力デバイス一覧</returns>
    IReadOnlyList<AudioOutputDeviceInfo> GetActiveOutputDevices();
}

/// <summary>
/// 音声出力デバイスの識別情報
/// </summary>
/// <param name="DeviceId">OS が割り当てる出力デバイス識別子</param>
/// <param name="FriendlyName">ユーザー表示用のデバイス名</param>
public sealed record AudioOutputDeviceInfo(string DeviceId, string FriendlyName);
