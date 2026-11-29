using System;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NLog;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// WASAPI（共有モード・EventSync・MMCSS）を標準とし、初期化失敗時に <see cref="WaveOutEvent"/> へ自動フォールバックする
/// <see cref="IAudioOutputFactory"/> の具象実装
/// </summary>
public sealed class AudioOutputFactory : IAudioOutputFactory
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    /// <summary>
    /// 出力バックエンドへ渡すレイテンシの最小値（ミリ秒）
    /// </summary>
    public const int MinOutputLatencyMs = 20;

    /// <summary>
    /// 出力バックエンドへ渡すレイテンシの最大値（ミリ秒）
    /// </summary>
    public const int MaxOutputLatencyMs = 500;

    /// <summary>
    /// レイテンシ未指定・不正値時に使用する既定値（ミリ秒）
    /// </summary>
    public const int DefaultOutputLatencyMs = 100;

    /// <summary>
    /// <see cref="WaveOutEvent"/> フォールバック時のバッファ数
    /// </summary>
    public const int WaveOutFallbackBuffers = 3;

    /// <summary>
    /// 既定の共有インスタンス
    /// </summary>
    public static AudioOutputFactory Instance { get; } = new();

    private readonly Func<int, IWavePlayer> _wasapiCreator;
    private readonly Func<int, IWavePlayer> _waveOutCreator;

    /// <summary>
    /// 既定の WASAPI / WaveOutEvent 生成構成で <see cref="AudioOutputFactory"/> を初期化します
    /// </summary>
    public AudioOutputFactory()
        : this(CreateDefaultWasapiOut, CreateDefaultWaveOutEvent)
    {
    }

    /// <summary>
    /// カスタム生成デリゲートを指定して <see cref="AudioOutputFactory"/> を初期化します（単体テスト・拡張用）
    /// </summary>
    /// <param name="wasapiCreator">WASAPI 出力デバイス生成デリゲート</param>
    /// <param name="waveOutCreator">フォールバック用 WaveOutEvent 生成デリゲート</param>
    /// <exception cref="ArgumentNullException">いずれかのデリゲートが null の場合</exception>
    public AudioOutputFactory(
        Func<int, IWavePlayer> wasapiCreator,
        Func<int, IWavePlayer> waveOutCreator)
    {
        _wasapiCreator = wasapiCreator ?? throw new ArgumentNullException(nameof(wasapiCreator));
        _waveOutCreator = waveOutCreator ?? throw new ArgumentNullException(nameof(waveOutCreator));
    }

    /// <summary>
    /// レイテンシ設定値を出力バックエンド向けの安全な範囲へ正規化します
    /// </summary>
    /// <param name="latencyMs">設定されたレイテンシ（ミリ秒）</param>
    /// <returns>正規化済みのレイテンシ（ミリ秒）</returns>
    public static int NormalizeLatencyMs(int latencyMs)
    {
        if (latencyMs <= 0)
        {
            return DefaultOutputLatencyMs;
        }

        return Math.Clamp(latencyMs, MinOutputLatencyMs, MaxOutputLatencyMs);
    }

    /// <inheritdoc />
    public AudioOutputCreationResult CreateAndInitOutputDevice(ISampleProvider sourceProvider, int latencyMs)
    {
        ArgumentNullException.ThrowIfNull(sourceProvider);

        int effectiveLatency = NormalizeLatencyMs(latencyMs);

        // 第一選択: WASAPI 共有モード + EventSync（Windows MMCSS による高優先度スケジュール）
        IWavePlayer? wasapiDevice = null;
        string? fallbackReason = null;
        try
        {
            wasapiDevice = _wasapiCreator(effectiveLatency);
            wasapiDevice.Init(sourceProvider);
            var initializedWasapi = wasapiDevice;
            wasapiDevice = null;
            return new AudioOutputCreationResult(
                initializedWasapi,
                AudioOutputBackend.WasapiSharedEventSync,
                IsFallback: false);
        }
        catch (Exception ex)
        {
            fallbackReason = $"{ex.GetType().Name}: {ex.Message}";
            Logger.Warn(
                ex,
                "WASAPI（共有モード・EventSync, latency={0}ms）の初期化に失敗したため WaveOutEvent へフォールバックします。",
                effectiveLatency);
        }
        finally
        {
            if (wasapiDevice != null)
            {
                try
                {
                    wasapiDevice.Dispose();
                }
                catch
                {
                    // フォールバック時の破棄失敗は無視
                }
            }
        }

        // フォールバック: WaveOutEvent
        IWavePlayer? waveOutDevice = null;
        try
        {
            waveOutDevice = _waveOutCreator(effectiveLatency);
            waveOutDevice.Init(sourceProvider);
            var initializedWaveOut = waveOutDevice;
            waveOutDevice = null;
            return new AudioOutputCreationResult(
                initializedWaveOut,
                AudioOutputBackend.WaveOutEvent,
                IsFallback: true,
                FallbackReason: fallbackReason);
        }
        finally
        {
            if (waveOutDevice != null)
            {
                try
                {
                    waveOutDevice.Dispose();
                }
                catch
                {
                }
            }
        }
    }

    private static IWavePlayer CreateDefaultWasapiOut(int latencyMs)
    {
        return new WasapiOut(AudioClientShareMode.Shared, useEventSync: true, latency: latencyMs);
    }

    private static IWavePlayer CreateDefaultWaveOutEvent(int latencyMs)
    {
        return new WaveOutEvent
        {
            DesiredLatency = latencyMs,
            NumberOfBuffers = WaveOutFallbackBuffers
        };
    }
}
