using NAudio.Wave;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// オーディオ出力デバイス（<see cref="IWavePlayer"/>）の生成・初期化およびフォールバック戦略を抽象化するファクトリ契約
/// </summary>
public interface IAudioOutputFactory
{
    /// <summary>
    /// 指定されたサンプルプロバイダーおよびレイテンシ設定で出力デバイスを生成・初期化します
    /// </summary>
    /// <param name="sourceProvider">出力デバイスへ接続するサンプルプロバイダー</param>
    /// <param name="latencyMs">要求レイテンシ（ミリ秒）</param>
    /// <returns>初期化済みの出力デバイスとバックエンド情報</returns>
    AudioOutputCreationResult CreateAndInitOutputDevice(ISampleProvider sourceProvider, int latencyMs);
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
    /// WinMM ベース WaveOutEvent（WASAPI 初期化失敗時の自動フォールバック）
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
