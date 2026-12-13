using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using NAudio.Wave;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// オーディオ出力デバイス（<see cref="IWavePlayer"/>）の生成・初期化およびフォールバック戦略を抽象化するファクトリ契約
/// </summary>
public interface IAudioOutputFactory
{
    /// <summary>
    /// 指定されたサンプルプロバイダーおよびレイテンシ設定で出力デバイスを生成・初期化します（既定: WASAPI 共有モード）
    /// </summary>
    /// <param name="sourceProvider">出力デバイスへ接続するサンプルプロバイダー</param>
    /// <param name="latencyMs">要求レイテンシ（ミリ秒）</param>
    /// <returns>初期化済みの出力デバイスとバックエンド情報</returns>
    AudioOutputCreationResult CreateAndInitOutputDevice(ISampleProvider sourceProvider, int latencyMs);

    /// <summary>
    /// 指定された出力モード（WASAPI 共有 / WASAPI 排他 / WaveOut）でサンプルプロバイダー用の出力デバイスを生成・初期化します
    /// </summary>
    /// <param name="sourceProvider">出力デバイスへ接続するサンプルプロバイダー</param>
    /// <param name="latencyMs">要求レイテンシ（ミリ秒）</param>
    /// <param name="outputMode">要求する出力モード</param>
    /// <returns>初期化済みの出力デバイスとバックエンド情報</returns>
    AudioOutputCreationResult CreateAndInitOutputDevice(ISampleProvider sourceProvider, int latencyMs, AudioOutputMode outputMode)
    {
        return CreateAndInitOutputDevice(sourceProvider, latencyMs);
    }

    /// <summary>
    /// 指定された出力モードおよび出力デバイス識別子でサンプルプロバイダー用の出力デバイスを生成・初期化します
    /// </summary>
    /// <param name="sourceProvider">出力デバイスへ接続するサンプルプロバイダー</param>
    /// <param name="latencyMs">要求レイテンシ（ミリ秒）</param>
    /// <param name="outputMode">要求する出力モード</param>
    /// <param name="outputDeviceId">出力デバイス識別子（WASAPI <c>MMDevice.ID</c>。<see langword="null"/> または空白時はシステム既定デバイス）</param>
    /// <returns>初期化済みの出力デバイスとバックエンド情報</returns>
    AudioOutputCreationResult CreateAndInitOutputDevice(
        ISampleProvider sourceProvider,
        int latencyMs,
        AudioOutputMode outputMode,
        string? outputDeviceId)
    {
        return CreateAndInitOutputDevice(sourceProvider, latencyMs, outputMode);
    }

    /// <summary>
    /// 指定された <see cref="IWaveProvider"/>（DoP 24-bit/32-bit コンテナ PCM 枠等）を出力モードに従って初期化します
    /// </summary>
    /// <param name="waveProvider">出力デバイスへ接続するウェーブプロバイダー</param>
    /// <param name="latencyMs">要求レイテンシ（ミリ秒）</param>
    /// <param name="outputMode">要求する出力モード</param>
    /// <param name="allowFallback">要求モード失敗時に下位バックエンドへフォールバックを許可する場合は true（DoP 排他専用時は false）</param>
    /// <returns>初期化済みの出力デバイスとバックエンド情報</returns>
    AudioOutputCreationResult CreateAndInitWaveProviderOutputDevice(
        IWaveProvider waveProvider,
        int latencyMs,
        AudioOutputMode outputMode,
        bool allowFallback = true)
    {
        return CreateAndInitOutputDevice(waveProvider.ToSampleProvider(), latencyMs, outputMode);
    }

    /// <summary>
    /// 指定された <see cref="IWaveProvider"/>（DoP 24-bit/32-bit コンテナ PCM 枠等）を出力モードおよび出力デバイス識別子に従って初期化します
    /// </summary>
    /// <param name="waveProvider">出力デバイスへ接続するウェーブプロバイダー</param>
    /// <param name="latencyMs">要求レイテンシ（ミリ秒）</param>
    /// <param name="outputMode">要求する出力モード</param>
    /// <param name="allowFallback">要求モード失敗時に下位バックエンドへフォールバックを許可する場合は true（DoP 排他専用時は false）</param>
    /// <param name="outputDeviceId">出力デバイス識別子（WASAPI <c>MMDevice.ID</c>。<see langword="null"/> または空白時はシステム既定デバイス）</param>
    /// <returns>初期化済みの出力デバイスとバックエンド情報</returns>
    AudioOutputCreationResult CreateAndInitWaveProviderOutputDevice(
        IWaveProvider waveProvider,
        int latencyMs,
        AudioOutputMode outputMode,
        bool allowFallback,
        string? outputDeviceId)
    {
        return CreateAndInitWaveProviderOutputDevice(waveProvider, latencyMs, outputMode, allowFallback);
    }
}

/// <summary>
/// オーディオ出力バックエンドの種別
/// </summary>
public enum AudioOutputBackend
{
    /// <summary>
    /// Windows Core Audio API (WASAPI) 共有モード・EventSync（MMCSS による高優先度スケジュール）
    /// </summary>
    WasapiSharedEventSync,

    /// <summary>
    /// Windows Core Audio API (WASAPI) 排他モード・EventSync（ビットパーフェクト / DoP 出力対応）
    /// </summary>
    WasapiExclusiveEventSync,

    /// <summary>
    /// WinMM ベース WaveOutEvent（明示選択または WASAPI 初期化失敗時の自動フォールバック）
    /// </summary>
    WaveOutEvent
}

/// <summary>
/// オーディオ出力デバイスの生成および初期化結果
/// </summary>
/// <param name="OutputDevice">初期化済みの出力デバイス</param>
/// <param name="Backend">採用された出力バックエンド種別</param>
/// <param name="IsFallback">フォールバック経路で生成された場合は <see langword="true"/></param>
/// <param name="FallbackReason">フォールバックが発生した場合の理由（正常時は <see langword="null"/>）</param>
public sealed record AudioOutputCreationResult(
    IWavePlayer OutputDevice,
    AudioOutputBackend Backend,
    bool IsFallback,
    string? FallbackReason = null);
