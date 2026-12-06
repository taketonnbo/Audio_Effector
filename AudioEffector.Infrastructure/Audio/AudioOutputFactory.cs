using System;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NLog;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// WASAPI（共有／排他モード・EventSync・MMCSS）および <see cref="WaveOutEvent"/> を出力モードに応じて生成・初期化し、
/// 排他・共有モード失敗時に段階的自動フォールバックを行う <see cref="IAudioOutputFactory"/> の具象実装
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

    private readonly Func<int, IWavePlayer> _wasapiSharedCreator;
    private readonly Func<int, IWavePlayer> _wasapiExclusiveCreator;
    private readonly Func<int, IWavePlayer> _waveOutCreator;

    /// <summary>
    /// 既定の WASAPI / WaveOutEvent 生成構成で <see cref="AudioOutputFactory"/> を初期化します
    /// </summary>
    public AudioOutputFactory()
        : this(CreateDefaultWasapiSharedOut, CreateDefaultWasapiExclusiveOut, CreateDefaultWaveOutEvent)
    {
    }

    /// <summary>
    /// カスタム生成デリゲートを指定して <see cref="AudioOutputFactory"/> を初期化します（単体テスト・拡張用）
    /// </summary>
    /// <param name="wasapiCreator">WASAPI 共有モード出力デバイス生成デリゲート</param>
    /// <param name="waveOutCreator">フォールバック用 WaveOutEvent 生成デリゲート</param>
    /// <exception cref="ArgumentNullException">いずれかのデリゲートが null の場合</exception>
    public AudioOutputFactory(
        Func<int, IWavePlayer> wasapiCreator,
        Func<int, IWavePlayer> waveOutCreator)
        : this(wasapiCreator, CreateDefaultWasapiExclusiveOut, waveOutCreator)
    {
    }

    /// <summary>
    /// 共有・排他・WaveOut の各生成デリゲートを指定して <see cref="AudioOutputFactory"/> を初期化します（単体テスト・拡張用）
    /// </summary>
    /// <param name="wasapiSharedCreator">WASAPI 共有モード生成デリゲート</param>
    /// <param name="wasapiExclusiveCreator">WASAPI 排他モード生成デリゲート</param>
    /// <param name="waveOutCreator">WaveOutEvent 生成デリゲート</param>
    public AudioOutputFactory(
        Func<int, IWavePlayer> wasapiSharedCreator,
        Func<int, IWavePlayer> wasapiExclusiveCreator,
        Func<int, IWavePlayer> waveOutCreator)
    {
        _wasapiSharedCreator = wasapiSharedCreator ?? throw new ArgumentNullException(nameof(wasapiSharedCreator));
        _wasapiExclusiveCreator = wasapiExclusiveCreator ?? throw new ArgumentNullException(nameof(wasapiExclusiveCreator));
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
        return CreateAndInitOutputDevice(sourceProvider, latencyMs, AudioOutputMode.WasapiShared);
    }

    /// <inheritdoc />
    public AudioOutputCreationResult CreateAndInitOutputDevice(
        ISampleProvider sourceProvider,
        int latencyMs,
        AudioOutputMode outputMode)
    {
        ArgumentNullException.ThrowIfNull(sourceProvider);
        return CreateAndInitCore(
            initAction: device => device.Init(sourceProvider),
            latencyMs: latencyMs,
            outputMode: outputMode);
    }

    /// <inheritdoc />
    public AudioOutputCreationResult CreateAndInitWaveProviderOutputDevice(
        IWaveProvider waveProvider,
        int latencyMs,
        AudioOutputMode outputMode,
        bool allowFallback = true)
    {
        ArgumentNullException.ThrowIfNull(waveProvider);
        return CreateAndInitCore(
            initAction: device => device.Init(waveProvider),
            latencyMs: latencyMs,
            outputMode: outputMode,
            allowFallback: allowFallback);
    }

    private AudioOutputCreationResult CreateAndInitCore(
        Action<IWavePlayer> initAction,
        int latencyMs,
        AudioOutputMode outputMode,
        bool allowFallback = true)
    {
        int effectiveLatency = NormalizeLatencyMs(latencyMs);

        if (outputMode == AudioOutputMode.WaveOut)
        {
            return CreateAndInitWaveOut(initAction, effectiveLatency, isFallback: false, fallbackReason: null);
        }

        string? fallbackReason = null;

        // WASAPI 排他モードが要求された場合は最優先で試行し、allowFallback 許可時のみ共有モードへ安全にフォールバック
        if (outputMode == AudioOutputMode.WasapiExclusive)
        {
            IWavePlayer? exclusiveDevice = null;
            try
            {
                exclusiveDevice = _wasapiExclusiveCreator(effectiveLatency);
                initAction(exclusiveDevice);
                var initializedExclusive = exclusiveDevice;
                exclusiveDevice = null;
                return new AudioOutputCreationResult(
                    initializedExclusive,
                    AudioOutputBackend.WasapiExclusiveEventSync,
                    IsFallback: false);
            }
            catch (Exception ex)
            {
                if (!allowFallback)
                {
                    throw;
                }

                fallbackReason = $"WASAPI 排他モード初期化失敗 ({ex.GetType().Name}: {ex.Message})";
                Logger.Warn(
                    ex,
                    "WASAPI（排他モード・EventSync, latency={0}ms）の初期化に失敗したため共有モードへフォールバックします。",
                    effectiveLatency);
            }
            finally
            {
                DisposeSafe(exclusiveDevice);
            }
        }

        // WASAPI 共有モード + EventSync（Windows MMCSS による高優先度スケジュール）
        IWavePlayer? wasapiDevice = null;
        try
        {
            wasapiDevice = _wasapiSharedCreator(effectiveLatency);
            initAction(wasapiDevice);
            var initializedWasapi = wasapiDevice;
            wasapiDevice = null;
            return new AudioOutputCreationResult(
                initializedWasapi,
                AudioOutputBackend.WasapiSharedEventSync,
                IsFallback: fallbackReason != null,
                FallbackReason: fallbackReason);
        }
        catch (Exception ex)
        {
            fallbackReason = fallbackReason == null
                ? $"{ex.GetType().Name}: {ex.Message}"
                : $"{fallbackReason} / 共有モードも失敗 ({ex.GetType().Name}: {ex.Message})";
            Logger.Warn(
                ex,
                "WASAPI（共有モード・EventSync, latency={0}ms）の初期化に失敗したため WaveOutEvent へフォールバックします。",
                effectiveLatency);
        }
        finally
        {
            DisposeSafe(wasapiDevice);
        }

        return CreateAndInitWaveOut(initAction, effectiveLatency, isFallback: true, fallbackReason: fallbackReason);
    }

    private AudioOutputCreationResult CreateAndInitWaveOut(
        Action<IWavePlayer> initAction,
        int effectiveLatency,
        bool isFallback,
        string? fallbackReason)
    {
        IWavePlayer? waveOutDevice = null;
        try
        {
            waveOutDevice = _waveOutCreator(effectiveLatency);
            initAction(waveOutDevice);
            var initializedWaveOut = waveOutDevice;
            waveOutDevice = null;
            return new AudioOutputCreationResult(
                initializedWaveOut,
                AudioOutputBackend.WaveOutEvent,
                IsFallback: isFallback,
                FallbackReason: fallbackReason);
        }
        finally
        {
            DisposeSafe(waveOutDevice);
        }
    }

    private static void DisposeSafe(IWavePlayer? device)
    {
        if (device == null)
        {
            return;
        }

        try
        {
            device.Dispose();
        }
        catch
        {
            // フォールバック時の破棄失敗は無視
        }
    }

    private static IWavePlayer CreateDefaultWasapiSharedOut(int latencyMs)
    {
        return new WasapiOut(AudioClientShareMode.Shared, useEventSync: true, latency: latencyMs);
    }

    private static IWavePlayer CreateDefaultWasapiExclusiveOut(int latencyMs)
    {
        return new WasapiOut(AudioClientShareMode.Exclusive, useEventSync: true, latency: latencyMs);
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
