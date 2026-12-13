using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NLog;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// WASAPI（共有／排他モード・EventSync・MMCSS）および <see cref="WaveOutEvent"/> を出力モードに応じて生成・初期化し、
/// 排他・共有モード失敗時に段階的自動フォールバックを行う <see cref="IAudioOutputFactory"/> の具象実装
/// </summary>
public sealed class AudioOutputFactory : IAudioOutputFactory
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private const int AudclntEDeviceInvalidated = unchecked((int)0x88890004);
    private const int AudclntEDeviceInUse = unchecked((int)0x8889000A);
    private const int AudclntEExclusiveModeNotAllowed = unchecked((int)0x8889000E);
    private const int AudclntEServiceNotRunning = unchecked((int)0x88890010);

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

    private readonly Func<string?, int, IWavePlayer> _wasapiSharedCreator;
    private readonly Func<string?, int, IWavePlayer> _wasapiExclusiveCreator;
    private readonly Func<string?, int, IWavePlayer> _waveOutCreator;
    private readonly Func<string?, IReadOnlyList<WaveFormat>, IReadOnlyList<WaveFormat>?>? _exclusiveFormatFilter;
    private readonly Func<string, bool>? _deviceAvailabilityChecker;
    private readonly Func<string, int>? _waveOutDeviceNumberResolver;

    /// <summary>
    /// 既定の WASAPI / WaveOutEvent 生成構成で <see cref="AudioOutputFactory"/> を初期化します
    /// </summary>
    public AudioOutputFactory()
        : this(
            CreateWasapiSharedOutForDevice,
            CreateWasapiExclusiveOutForDevice,
            CreateWaveOutEventForDevice,
            FilterSupportedExclusiveFormats,
            IsRenderDeviceActive,
            ResolveWaveOutDeviceNumber)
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
        : this(wasapiCreator, CreateDefaultWasapiExclusiveOut, waveOutCreator, exclusiveFormatFilter: null)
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
        : this(wasapiSharedCreator, wasapiExclusiveCreator, waveOutCreator, exclusiveFormatFilter: null)
    {
    }

    /// <summary>
    /// 共有・排他・WaveOut 生成デリゲートおよび排他フォーマット事前照会デリゲートを指定して初期化します（単体テスト用）
    /// </summary>
    /// <param name="wasapiSharedCreator">WASAPI 共有モード生成デリゲート</param>
    /// <param name="wasapiExclusiveCreator">WASAPI 排他モード生成デリゲート</param>
    /// <param name="waveOutCreator">WaveOutEvent 生成デリゲート</param>
    /// <param name="exclusiveFormatSupportChecker">排他フォーマット対応可否を判定するデリゲート（<see langword="null"/> 時は事前照会なし）</param>
    internal AudioOutputFactory(
        Func<int, IWavePlayer> wasapiSharedCreator,
        Func<int, IWavePlayer> wasapiExclusiveCreator,
        Func<int, IWavePlayer> waveOutCreator,
        Func<WaveFormat, bool>? exclusiveFormatSupportChecker)
        : this(
            wasapiSharedCreator,
            wasapiExclusiveCreator,
            waveOutCreator,
            exclusiveFormatSupportChecker != null
                ? CreateFilterFromPredicate(exclusiveFormatSupportChecker)
                : null)
    {
    }

    /// <summary>
    /// デバイス ID 対応の共有・排他・WaveOut 生成デリゲートを指定して初期化します（単体テスト用）
    /// </summary>
    /// <param name="wasapiSharedCreator">デバイス ID 対応 WASAPI 共有モード生成デリゲート</param>
    /// <param name="wasapiExclusiveCreator">デバイス ID 対応 WASAPI 排他モード生成デリゲート</param>
    /// <param name="waveOutCreator">デバイス ID 対応 WaveOutEvent 生成デリゲート</param>
    /// <param name="exclusiveFormatFilter">デバイス ID 対応の排他フォーマット事前照会デリゲート（省略可）</param>
    /// <param name="deviceAvailabilityChecker">指定デバイス ID の接続・有効状態判定デリゲート（省略時は常に利用可能とみなす）</param>
    /// <param name="waveOutDeviceNumberResolver">WaveOut デバイス番号解決デリゲート（省略時は事前解決を行わず <paramref name="waveOutCreator"/> へ直接委譲）</param>
    internal AudioOutputFactory(
        Func<string?, int, IWavePlayer> wasapiSharedCreator,
        Func<string?, int, IWavePlayer> wasapiExclusiveCreator,
        Func<string?, int, IWavePlayer> waveOutCreator,
        Func<string?, IReadOnlyList<WaveFormat>, IReadOnlyList<WaveFormat>?>? exclusiveFormatFilter = null,
        Func<string, bool>? deviceAvailabilityChecker = null,
        Func<string, int>? waveOutDeviceNumberResolver = null)
    {
        _wasapiSharedCreator = wasapiSharedCreator ?? throw new ArgumentNullException(nameof(wasapiSharedCreator));
        _wasapiExclusiveCreator = wasapiExclusiveCreator ?? throw new ArgumentNullException(nameof(wasapiExclusiveCreator));
        _waveOutCreator = waveOutCreator ?? throw new ArgumentNullException(nameof(waveOutCreator));
        _exclusiveFormatFilter = exclusiveFormatFilter;
        _deviceAvailabilityChecker = deviceAvailabilityChecker;
        _waveOutDeviceNumberResolver = waveOutDeviceNumberResolver;
    }

    private AudioOutputFactory(
        Func<int, IWavePlayer> wasapiSharedCreator,
        Func<int, IWavePlayer> wasapiExclusiveCreator,
        Func<int, IWavePlayer> waveOutCreator,
        Func<IReadOnlyList<WaveFormat>, IReadOnlyList<WaveFormat>?>? exclusiveFormatFilter)
    {
        ArgumentNullException.ThrowIfNull(wasapiSharedCreator);
        ArgumentNullException.ThrowIfNull(wasapiExclusiveCreator);
        ArgumentNullException.ThrowIfNull(waveOutCreator);

        _wasapiSharedCreator = (_, latency) => wasapiSharedCreator(latency);
        _wasapiExclusiveCreator = (_, latency) => wasapiExclusiveCreator(latency);
        _waveOutCreator = (_, latency) => waveOutCreator(latency);
        _exclusiveFormatFilter = exclusiveFormatFilter != null
            ? (_, candidates) => exclusiveFormatFilter(candidates)
            : null;
        _deviceAvailabilityChecker = null;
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
        return CreateAndInitOutputDevice(sourceProvider, latencyMs, AudioOutputMode.WasapiShared, outputDeviceId: null);
    }

    /// <inheritdoc />
    public AudioOutputCreationResult CreateAndInitOutputDevice(
        ISampleProvider sourceProvider,
        int latencyMs,
        AudioOutputMode outputMode)
    {
        return CreateAndInitOutputDevice(sourceProvider, latencyMs, outputMode, outputDeviceId: null);
    }

    /// <inheritdoc />
    public AudioOutputCreationResult CreateAndInitOutputDevice(
        ISampleProvider sourceProvider,
        int latencyMs,
        AudioOutputMode outputMode,
        string? outputDeviceId)
    {
        ArgumentNullException.ThrowIfNull(sourceProvider);

        string? effectiveDeviceId = ResolveEffectiveDeviceId(outputDeviceId, out string? deviceFallbackReason);

        if (outputMode == AudioOutputMode.WasapiExclusive)
        {
            int effectiveLatency = NormalizeLatencyMs(latencyMs);
            AudioOutputCreationResult? exclusiveResult = TryCreateAndInitExclusiveFromSampleProvider(
                sourceProvider,
                effectiveLatency,
                effectiveDeviceId,
                deviceFallbackReason,
                out string? exclusiveFallbackReason);
            if (exclusiveResult != null)
            {
                return exclusiveResult;
            }

            string? combinedReason = CombineFallbackReasons(deviceFallbackReason, exclusiveFallbackReason);
            return CreateAndInitSharedOrWaveOut(
                initAction: device => device.Init(sourceProvider),
                effectiveLatency: effectiveLatency,
                initialFallbackReason: combinedReason,
                outputDeviceId: effectiveDeviceId);
        }

        return CreateAndInitCore(
            initAction: device => device.Init(sourceProvider),
            latencyMs: latencyMs,
            outputMode: outputMode,
            allowFallback: true,
            outputDeviceId: effectiveDeviceId,
            initialFallbackReason: deviceFallbackReason);
    }

    /// <inheritdoc />
    public AudioOutputCreationResult CreateAndInitWaveProviderOutputDevice(
        IWaveProvider waveProvider,
        int latencyMs,
        AudioOutputMode outputMode,
        bool allowFallback = true)
    {
        return CreateAndInitWaveProviderOutputDevice(waveProvider, latencyMs, outputMode, allowFallback, outputDeviceId: null);
    }

    /// <inheritdoc />
    public AudioOutputCreationResult CreateAndInitWaveProviderOutputDevice(
        IWaveProvider waveProvider,
        int latencyMs,
        AudioOutputMode outputMode,
        bool allowFallback,
        string? outputDeviceId)
    {
        ArgumentNullException.ThrowIfNull(waveProvider);

        string? effectiveDeviceId = ResolveEffectiveDeviceId(outputDeviceId, out string? deviceFallbackReason);

        if (waveProvider is DsdDoPWaveProvider dopProvider)
        {
            return CreateAndInitDoPExclusiveOutputDevice(dopProvider, latencyMs, outputMode, effectiveDeviceId, deviceFallbackReason);
        }

        return CreateAndInitCore(
            initAction: device => device.Init(waveProvider),
            latencyMs: latencyMs,
            outputMode: outputMode,
            allowFallback: allowFallback,
            outputDeviceId: effectiveDeviceId,
            initialFallbackReason: deviceFallbackReason);
    }

    private AudioOutputCreationResult CreateAndInitCore(
        Action<IWavePlayer> initAction,
        int latencyMs,
        AudioOutputMode outputMode,
        bool allowFallback = true,
        string? outputDeviceId = null,
        string? initialFallbackReason = null)
    {
        int effectiveLatency = NormalizeLatencyMs(latencyMs);

        if (outputMode == AudioOutputMode.WaveOut)
        {
            return CreateAndInitWaveOutWithDeviceFallback(
                initAction,
                effectiveLatency,
                outputDeviceId,
                isFallback: initialFallbackReason != null,
                fallbackReason: initialFallbackReason);
        }

        string? fallbackReason = initialFallbackReason;

        // WASAPI 排他モードが要求された場合は最優先で試行し、allowFallback 許可時のみ共有モードへ安全にフォールバック
        if (outputMode == AudioOutputMode.WasapiExclusive)
        {
            IWavePlayer? exclusiveDevice = null;
            try
            {
                exclusiveDevice = _wasapiExclusiveCreator(outputDeviceId, effectiveLatency);
                initAction(exclusiveDevice);
                exclusiveDevice = WrapExclusiveDevice(exclusiveDevice);
                var initializedExclusive = exclusiveDevice;
                exclusiveDevice = null;
                return new AudioOutputCreationResult(
                    initializedExclusive,
                    AudioOutputBackend.WasapiExclusiveEventSync,
                    IsFallback: fallbackReason != null,
                    FallbackReason: fallbackReason);
            }
            catch (Exception ex)
            {
                if (!allowFallback)
                {
                    throw;
                }

                fallbackReason = CombineFallbackReasons(
                    fallbackReason,
                    $"WASAPI 排他モード初期化失敗 ({ex.GetType().Name}: {ex.Message})");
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

        return CreateAndInitSharedOrWaveOut(initAction, effectiveLatency, fallbackReason, outputDeviceId);
    }

    private AudioOutputCreationResult CreateAndInitSharedOrWaveOut(
        Action<IWavePlayer> initAction,
        int effectiveLatency,
        string? initialFallbackReason,
        string? outputDeviceId)
    {
        string? fallbackReason = initialFallbackReason;

        // WASAPI 共有モード + EventSync（Windows MMCSS による高優先度スケジュール）
        IWavePlayer? wasapiDevice = null;
        try
        {
            wasapiDevice = _wasapiSharedCreator(outputDeviceId, effectiveLatency);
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
                "WASAPI（共有モード・EventSync, latency={0}ms, deviceId={1}）の初期化に失敗しました。",
                effectiveLatency,
                outputDeviceId ?? "(default)");
        }
        finally
        {
            DisposeSafe(wasapiDevice);
        }

        // 指定デバイスでの WASAPI 共有初期化に失敗した場合は、まずシステム既定デバイスの WASAPI 共有へフォールバックを試みる
        if (outputDeviceId != null)
        {
            IWavePlayer? defaultWasapiDevice = null;
            try
            {
                defaultWasapiDevice = _wasapiSharedCreator(null, effectiveLatency);
                initAction(defaultWasapiDevice);
                var initializedDefault = defaultWasapiDevice;
                defaultWasapiDevice = null;
                Logger.Warn(
                    "指定出力デバイス（{0}）の初期化に失敗したため、システム既定デバイスの WASAPI 共有モードへフォールバックしました。",
                    outputDeviceId);
                return new AudioOutputCreationResult(
                    initializedDefault,
                    AudioOutputBackend.WasapiSharedEventSync,
                    IsFallback: true,
                    FallbackReason: CombineFallbackReasons(
                        fallbackReason,
                        "指定出力デバイスの初期化に失敗したためシステム既定デバイスへフォールバックしました"));
            }
            catch (Exception ex)
            {
                fallbackReason = $"{fallbackReason} / 既定デバイス共有モードも失敗 ({ex.GetType().Name}: {ex.Message})";
                Logger.Warn(
                    ex,
                    "システム既定デバイスの WASAPI（共有モード・EventSync, latency={0}ms）初期化にも失敗したため WaveOutEvent へフォールバックします。",
                    effectiveLatency);
            }
            finally
            {
                DisposeSafe(defaultWasapiDevice);
            }
        }

        return CreateAndInitWaveOutWithDeviceFallback(
            initAction,
            effectiveLatency,
            outputDeviceId,
            isFallback: true,
            fallbackReason: fallbackReason);
    }

    private AudioOutputCreationResult? TryCreateAndInitExclusiveFromSampleProvider(
        ISampleProvider sourceProvider,
        int effectiveLatency,
        string? outputDeviceId,
        string? deviceFallbackReason,
        out string? fallbackReason)
    {
        WaveFormat sourceFormat = sourceProvider.WaveFormat;
        IReadOnlyList<ExclusiveFormatCandidate> allCandidates = BuildExclusiveCandidates(sourceProvider);
        IReadOnlyList<ExclusiveFormatCandidate> candidatesToTry = allCandidates;

        if (_exclusiveFormatFilter != null)
        {
            var candidateFormats = new WaveFormat[allCandidates.Count];
            for (int i = 0; i < allCandidates.Count; i++)
            {
                candidateFormats[i] = allCandidates[i].Format;
            }

            IReadOnlyList<WaveFormat>? supportedFormats = _exclusiveFormatFilter(outputDeviceId, candidateFormats);
            if (supportedFormats != null)
            {
                if (supportedFormats.Count == 0)
                {
                    fallbackReason = $"WASAPI 排他モード対応フォーマットなし ({sourceFormat.SampleRate}Hz/{sourceFormat.Channels}ch, 全 {allCandidates.Count} 候補非対応)";
                    Logger.Warn(
                        "WASAPI（排他モード・EventSync, latency={0}ms, {1}Hz/{2}ch）は全 {3} 候補フォーマットが非対応のため共有モードへフォールバックします。",
                        effectiveLatency,
                        sourceFormat.SampleRate,
                        sourceFormat.Channels,
                        allCandidates.Count);
                    return null;
                }

                var filtered = new List<ExclusiveFormatCandidate>(supportedFormats.Count);
                foreach (ExclusiveFormatCandidate candidate in allCandidates)
                {
                    if (ContainsFormat(supportedFormats, candidate.Format))
                    {
                        filtered.Add(candidate);
                    }
                }

                if (filtered.Count == 0)
                {
                    fallbackReason = $"WASAPI 排他モード対応フォーマットなし ({sourceFormat.SampleRate}Hz/{sourceFormat.Channels}ch)";
                    Logger.Warn(
                        "WASAPI（排他モード・EventSync, latency={0}ms, {1}Hz/{2}ch）の一致候補がないため共有モードへフォールバックします。",
                        effectiveLatency,
                        sourceFormat.SampleRate,
                        sourceFormat.Channels);
                    return null;
                }

                candidatesToTry = filtered;
            }
        }

        var attemptSummaries = new List<string>(candidatesToTry.Count);
        Exception? lastException = null;

        foreach (ExclusiveFormatCandidate candidate in candidatesToTry)
        {
            IWavePlayer? exclusiveDevice = null;
            try
            {
                exclusiveDevice = _wasapiExclusiveCreator(outputDeviceId, effectiveLatency);
                IWaveProvider waveProvider = candidate.CreateProvider();
                exclusiveDevice.Init(waveProvider);
                exclusiveDevice = WrapExclusiveDevice(exclusiveDevice);

                Logger.Info(
                    "WASAPI（排他モード・EventSync, latency={0}ms）をフォーマット [{1}]（{2}Hz/{3}ch）で初期化しました。",
                    effectiveLatency,
                    candidate.Label,
                    sourceFormat.SampleRate,
                    sourceFormat.Channels);

                var initializedExclusive = exclusiveDevice;
                exclusiveDevice = null;

                fallbackReason = null;
                return new AudioOutputCreationResult(
                    initializedExclusive,
                    AudioOutputBackend.WasapiExclusiveEventSync,
                    IsFallback: deviceFallbackReason != null,
                    FallbackReason: deviceFallbackReason);
            }
            catch (Exception ex)
            {
                lastException = ex;
                attemptSummaries.Add($"{candidate.Label}: {ex.GetType().Name}");
                Logger.Debug(
                    ex,
                    "WASAPI 排他モード候補 [{0}]（{1}Hz/{2}ch）の初期化に失敗しました。",
                    candidate.Label,
                    sourceFormat.SampleRate,
                    sourceFormat.Channels);

                if (IsNonFormatExclusiveFailure(ex))
                {
                    break;
                }
            }
            finally
            {
                DisposeSafe(exclusiveDevice);
            }
        }

        string attemptsText = string.Join(", ", attemptSummaries);
        string lastErrorText = lastException != null
            ? $"{lastException.GetType().Name}: {lastException.Message}"
            : "不明なエラー";
        fallbackReason = $"WASAPI 排他モード初期化失敗 ({lastErrorText} / 試行: {attemptsText})";
        Logger.Warn(
            lastException,
            "WASAPI（排他モード・EventSync, latency={0}ms, {1}Hz/{2}ch）の初期化に失敗したため共有モードへフォールバックします。試行結果: {3}",
            effectiveLatency,
            sourceFormat.SampleRate,
            sourceFormat.Channels,
            attemptsText);

        return null;
    }

    private AudioOutputCreationResult CreateAndInitDoPExclusiveOutputDevice(
        DsdDoPWaveProvider dopProvider,
        int latencyMs,
        AudioOutputMode outputMode,
        string? outputDeviceId,
        string? deviceFallbackReason)
    {
        // 原典不変条件 CN-PLY-INV-005: DoP 信号は共有ミキサーや WaveOut へ一切通過させない
        if (outputMode != AudioOutputMode.WasapiExclusive)
        {
            Logger.Warn("DoP 出力に対して WASAPI 排他以外の出力モード（{0}）が要求されたため初期化を拒否しました。", outputMode);
            throw new NotSupportedException($"DoP ネイティブ出力には WASAPI 排他モードが必要です（要求モード: {outputMode}）。");
        }

        int effectiveLatency = NormalizeLatencyMs(latencyMs);
        WaveFormat initialFormat = dopProvider.WaveFormat;
        int dopSampleRate = initialFormat.SampleRate;
        int channels = initialFormat.Channels;
        bool wasAtStart = dopProvider.Position == 0;

        IReadOnlyList<DoPExclusiveFormatCandidate> allCandidates = BuildDoPExclusiveCandidates(dopProvider);
        IReadOnlyList<DoPExclusiveFormatCandidate> candidatesToTry = allCandidates;

        if (_exclusiveFormatFilter != null)
        {
            var candidateFormats = new WaveFormat[allCandidates.Count];
            for (int i = 0; i < allCandidates.Count; i++)
            {
                candidateFormats[i] = allCandidates[i].Format;
            }

            IReadOnlyList<WaveFormat>? supportedFormats = _exclusiveFormatFilter(outputDeviceId, candidateFormats);
            if (supportedFormats != null)
            {
                if (supportedFormats.Count == 0)
                {
                    Logger.Warn(
                        "WASAPI（排他モード・EventSync・DoP, latency={0}ms, {1}Hz/{2}ch）は全 {3} 候補の DoP コンテナが非対応のため DoP 出力を中止します。",
                        effectiveLatency,
                        dopSampleRate,
                        channels,
                        allCandidates.Count);
                    throw new NotSupportedException(
                        $"WASAPI 排他モードで対応する DoP コンテナフォーマットがありません ({dopSampleRate}Hz/{channels}ch, 全 {allCandidates.Count} 候補非対応)。");
                }

                var filtered = new List<DoPExclusiveFormatCandidate>(supportedFormats.Count);
                foreach (DoPExclusiveFormatCandidate candidate in allCandidates)
                {
                    if (ContainsFormat(supportedFormats, candidate.Format))
                    {
                        filtered.Add(candidate);
                    }
                }

                if (filtered.Count == 0)
                {
                    Logger.Warn(
                        "WASAPI（排他モード・EventSync・DoP, latency={0}ms, {1}Hz/{2}ch）の一致 DoP コンテナ候補がないため DoP 出力を中止します。",
                        effectiveLatency,
                        dopSampleRate,
                        channels);
                    throw new NotSupportedException(
                        $"WASAPI 排他モードで一致する DoP コンテナフォーマットがありません ({dopSampleRate}Hz/{channels}ch)。");
                }

                candidatesToTry = filtered;
            }
        }

        var attemptSummaries = new List<string>(candidatesToTry.Count);
        Exception? lastException = null;

        foreach (DoPExclusiveFormatCandidate candidate in candidatesToTry)
        {
            IWavePlayer? exclusiveDevice = null;
            try
            {
                dopProvider.SetContainerFormat(candidate.ContainerFormat);
                if (wasAtStart && dopProvider.Position != 0)
                {
                    dopProvider.Position = 0;
                }

                exclusiveDevice = _wasapiExclusiveCreator(outputDeviceId, effectiveLatency);
                exclusiveDevice.Init(dopProvider);
                exclusiveDevice = WrapExclusiveDevice(exclusiveDevice);

                Logger.Info(
                    "WASAPI（排他モード・EventSync・DoP, latency={0}ms）をコンテナ形式 [{1}]（{2}Hz/{3}ch）で初期化しました。",
                    effectiveLatency,
                    candidate.Label,
                    dopSampleRate,
                    channels);

                var initializedExclusive = exclusiveDevice;
                exclusiveDevice = null;
                return new AudioOutputCreationResult(
                    initializedExclusive,
                    AudioOutputBackend.WasapiExclusiveEventSync,
                    IsFallback: deviceFallbackReason != null,
                    FallbackReason: deviceFallbackReason);
            }
            catch (Exception ex)
            {
                lastException = ex;
                attemptSummaries.Add($"{candidate.Label}: {ex.GetType().Name}");
                Logger.Debug(
                    ex,
                    "WASAPI 排他モード（DoP）コンテナ候補 [{0}]（{1}Hz/{2}ch）の初期化に失敗しました。",
                    candidate.Label,
                    dopSampleRate,
                    channels);

                if (IsNonFormatExclusiveFailure(ex))
                {
                    break;
                }
            }
            finally
            {
                DisposeSafe(exclusiveDevice);
            }
        }

        string attemptsText = string.Join(", ", attemptSummaries);
        Logger.Warn(
            lastException,
            "WASAPI（排他モード・EventSync・DoP, latency={0}ms, {1}Hz/{2}ch）の全 DoP コンテナ候補の初期化に失敗しました（共有モードへはフォールバックしません）。試行結果: {3}",
            effectiveLatency,
            dopSampleRate,
            channels,
            attemptsText);

        if (lastException != null)
        {
            ExceptionDispatchInfo.Capture(lastException).Throw();
        }

        throw new NotSupportedException(
            $"WASAPI 排他モード（DoP）の初期化に失敗しました ({dopSampleRate}Hz/{channels}ch, 試行: {attemptsText})。");
    }

    /// <summary>
    /// <see cref="DsdDoPWaveProvider"/> に対して WASAPI 排他モードで試行する DoP コンテナ候補一覧を優先順で構築します
    /// </summary>
    /// <param name="dopProvider">対象の DoP プロバイダー</param>
    /// <returns>32-bit コンテナ優先で並べた DoP 排他出力候補一覧</returns>
    internal static IReadOnlyList<DoPExclusiveFormatCandidate> BuildDoPExclusiveCandidates(DsdDoPWaveProvider dopProvider)
    {
        WaveFormat sourceFormat = dopProvider.WaveFormat;
        int dopSampleRate = sourceFormat.SampleRate;
        int channels = sourceFormat.Channels;

        return
        [
            new DoPExclusiveFormatCandidate(
                "32-bit PCM (Extensible)",
                DoPContainerFormat.Pcm32Extensible,
                DsdDoPWaveProvider.CreateWaveFormat(dopSampleRate, channels, DoPContainerFormat.Pcm32Extensible).Format),
            new DoPExclusiveFormatCandidate(
                "32-bit PCM",
                DoPContainerFormat.Pcm32,
                DsdDoPWaveProvider.CreateWaveFormat(dopSampleRate, channels, DoPContainerFormat.Pcm32).Format),
            new DoPExclusiveFormatCandidate(
                "24-bit in 32-bit PCM (Extensible)",
                DoPContainerFormat.Pcm24In32Extensible,
                DsdDoPWaveProvider.CreateWaveFormat(dopSampleRate, channels, DoPContainerFormat.Pcm24In32Extensible).Format),
            new DoPExclusiveFormatCandidate(
                "24-bit PCM (Extensible)",
                DoPContainerFormat.Pcm24PackedExtensible,
                DsdDoPWaveProvider.CreateWaveFormat(dopSampleRate, channels, DoPContainerFormat.Pcm24PackedExtensible).Format),
            new DoPExclusiveFormatCandidate(
                "24-bit PCM",
                DoPContainerFormat.Pcm24Packed,
                DsdDoPWaveProvider.CreateWaveFormat(dopSampleRate, channels, DoPContainerFormat.Pcm24Packed).Format)
        ];
    }

    /// <summary>
    /// 32-bit IEEE Float の <see cref="ISampleProvider"/> から WASAPI 排他モード用に試行するフォーマット候補一覧を優先順で構築します
    /// </summary>
    /// <param name="sourceProvider">変換元のサンプルプロバイダー</param>
    /// <returns>高ビット深度から順に並べた排他出力候補一覧</returns>
    internal static IReadOnlyList<ExclusiveFormatCandidate> BuildExclusiveCandidates(ISampleProvider sourceProvider)
    {
        WaveFormat sourceFormat = sourceProvider.WaveFormat;
        int sampleRate = sourceFormat.SampleRate;
        int channels = sourceFormat.Channels;

        return
        [
            new ExclusiveFormatCandidate(
                "32-bit PCM (Extensible)",
                new PcmWaveFormatExtensible(sampleRate, containerBitsPerSample: 32, validBitsPerSample: 32, channels: channels),
                () => new SampleToPcmWaveProvider(sourceProvider, PcmOutputFormat.Pcm32, useExtensibleFormat: true)),
            new ExclusiveFormatCandidate(
                "32-bit PCM",
                new WaveFormat(sampleRate, bits: 32, channels: channels),
                () => new SampleToPcmWaveProvider(sourceProvider, PcmOutputFormat.Pcm32, useExtensibleFormat: false)),
            new ExclusiveFormatCandidate(
                "24-bit in 32-bit PCM (Extensible)",
                new PcmWaveFormatExtensible(sampleRate, containerBitsPerSample: 32, validBitsPerSample: 24, channels: channels),
                () => new SampleToPcmWaveProvider(sourceProvider, PcmOutputFormat.Pcm24In32, useExtensibleFormat: true)),
            new ExclusiveFormatCandidate(
                "24-bit PCM (Extensible)",
                new PcmWaveFormatExtensible(sampleRate, containerBitsPerSample: 24, validBitsPerSample: 24, channels: channels),
                () => new SampleToPcmWaveProvider(sourceProvider, PcmOutputFormat.Pcm24, useExtensibleFormat: true)),
            new ExclusiveFormatCandidate(
                "24-bit PCM",
                new WaveFormat(sampleRate, bits: 24, channels: channels),
                () => new SampleToPcmWaveProvider(sourceProvider, PcmOutputFormat.Pcm24, useExtensibleFormat: false)),
            new ExclusiveFormatCandidate(
                "16-bit PCM (Extensible)",
                new PcmWaveFormatExtensible(sampleRate, containerBitsPerSample: 16, validBitsPerSample: 16, channels: channels),
                () => new SampleToPcmWaveProvider(sourceProvider, PcmOutputFormat.Pcm16, useExtensibleFormat: true)),
            new ExclusiveFormatCandidate(
                "16-bit PCM",
                new WaveFormat(sampleRate, bits: 16, channels: channels),
                () => new SampleToPcmWaveProvider(sourceProvider, PcmOutputFormat.Pcm16, useExtensibleFormat: false)),
            new ExclusiveFormatCandidate(
                "32-bit IEEE Float",
                WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels),
                () => new SampleToWaveProvider(sourceProvider))
        ];
    }

    private static bool ContainsFormat(IReadOnlyList<WaveFormat> formats, WaveFormat target)
    {
        for (int i = 0; i < formats.Count; i++)
        {
            if (Equals(formats[i], target))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNonFormatExclusiveFailure(Exception ex)
    {
        return ex is COMException comEx && comEx.ErrorCode is
            AudclntEDeviceInUse or
            AudclntEExclusiveModeNotAllowed or
            AudclntEDeviceInvalidated or
            AudclntEServiceNotRunning;
    }

    private static Func<IReadOnlyList<WaveFormat>, IReadOnlyList<WaveFormat>?> CreateFilterFromPredicate(
        Func<WaveFormat, bool> predicate)
    {
        return candidates =>
        {
            try
            {
                var supported = new List<WaveFormat>(candidates.Count);
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (predicate(candidates[i]))
                    {
                        supported.Add(candidates[i]);
                    }
                }

                return supported;
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "WASAPI 排他フォーマット事前照会で例外が発生したため直接試行へ移行します。");
                return null;
            }
        };
    }

    private static IReadOnlyList<WaveFormat>? FilterSupportedExclusiveFormats(
        string? outputDeviceId,
        IReadOnlyList<WaveFormat> candidates)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using MMDevice device = ResolveMmDeviceOrDefault(enumerator, outputDeviceId);
            using AudioClient audioClient = device.AudioClient;

            var supported = new List<WaveFormat>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                WaveFormat candidate = candidates[i];
                try
                {
                    if (audioClient.IsFormatSupported(AudioClientShareMode.Exclusive, candidate))
                    {
                        supported.Add(candidate);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Debug(ex, "WASAPI 排他フォーマット事前照会で例外が発生しました: {0}", candidate);
                }
            }

            return supported;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "オーディオデバイスの排他フォーマット事前照会に失敗したため直接試行へ移行します。");
            return null;
        }
    }

    /// <summary>
    /// WASAPI 排他モード初期化で試行するフォーマット候補定義
    /// </summary>
    /// <param name="Label">ログ・診断用のフォーマット表示ラベル</param>
    /// <param name="Format">事前照会および出力用の <see cref="WaveFormat"/></param>
    /// <param name="CreateProvider">実際の初期化時に変換 <see cref="IWaveProvider"/> を生成するファクトリ</param>
    internal sealed record ExclusiveFormatCandidate(
        string Label,
        WaveFormat Format,
        Func<IWaveProvider> CreateProvider);

    /// <summary>
    /// WASAPI 排他モード DoP 初期化で試行するコンテナフォーマット候補定義
    /// </summary>
    /// <param name="Label">ログ・診断用のフォーマット表示ラベル</param>
    /// <param name="ContainerFormat">対応する <see cref="DoPContainerFormat"/></param>
    /// <param name="Format">事前照会および出力用の <see cref="WaveFormat"/></param>
    internal sealed record DoPExclusiveFormatCandidate(
        string Label,
        DoPContainerFormat ContainerFormat,
        WaveFormat Format);

    private AudioOutputCreationResult CreateAndInitWaveOutWithDeviceFallback(
        Action<IWavePlayer> initAction,
        int effectiveLatency,
        string? outputDeviceId,
        bool isFallback,
        string? fallbackReason)
    {
        string? targetDeviceId = outputDeviceId;
        bool effectiveIsFallback = isFallback;
        string? effectiveFallbackReason = fallbackReason;

        if (targetDeviceId != null && _waveOutDeviceNumberResolver != null)
        {
            int resolvedDeviceNumber = _waveOutDeviceNumberResolver(targetDeviceId);
            if (resolvedDeviceNumber < 0)
            {
                effectiveIsFallback = true;
                effectiveFallbackReason = CombineFallbackReasons(
                    effectiveFallbackReason,
                    "WaveOut で一致する出力デバイスが見つからないためシステム既定デバイスへフォールバックしました");
                targetDeviceId = null;
            }
        }

        IWavePlayer? waveOutDevice = null;
        try
        {
            waveOutDevice = _waveOutCreator(targetDeviceId, effectiveLatency);
            initAction(waveOutDevice);
            var initializedWaveOut = waveOutDevice;
            waveOutDevice = null;
            return new AudioOutputCreationResult(
                initializedWaveOut,
                AudioOutputBackend.WaveOutEvent,
                IsFallback: effectiveIsFallback,
                FallbackReason: effectiveFallbackReason);
        }
        catch (Exception ex) when (targetDeviceId != null)
        {
            DisposeSafe(waveOutDevice);
            waveOutDevice = null;

            string combinedReason = CombineFallbackReasons(
                effectiveFallbackReason,
                $"指定出力デバイスの WaveOut 初期化に失敗したためシステム既定デバイスへフォールバックしました ({ex.GetType().Name}: {ex.Message})")
                ?? $"WaveOut フォールバック ({ex.GetType().Name}: {ex.Message})";
            Logger.Warn(
                ex,
                "指定出力デバイス（{0}）の WaveOutEvent 初期化に失敗したため、システム既定デバイスへフォールバックします。",
                targetDeviceId);

            return CreateAndInitWaveOutWithDeviceFallback(
                initAction,
                effectiveLatency,
                outputDeviceId: null,
                isFallback: true,
                fallbackReason: combinedReason);
        }
        finally
        {
            DisposeSafe(waveOutDevice);
        }
    }

    private string? ResolveEffectiveDeviceId(string? outputDeviceId, out string? fallbackReason)
    {
        fallbackReason = null;
        string? normalized = NormalizeOutputDeviceId(outputDeviceId);
        if (normalized == null)
        {
            return null;
        }

        if (_deviceAvailabilityChecker != null && !_deviceAvailabilityChecker(normalized))
        {
            fallbackReason = "指定された出力デバイスが未接続または無効のため、システム既定デバイスへフォールバックしました";
            Logger.Warn(
                "指定された出力デバイス（{0}）は未接続または無効のため、システム既定デバイスへフォールバックします。",
                normalized);
            return null;
        }

        return normalized;
    }

    private static string? NormalizeOutputDeviceId(string? outputDeviceId)
    {
        return string.IsNullOrWhiteSpace(outputDeviceId) ? null : outputDeviceId.Trim();
    }

    private static string? CombineFallbackReasons(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first))
        {
            return string.IsNullOrWhiteSpace(second) ? null : second;
        }

        if (string.IsNullOrWhiteSpace(second))
        {
            return first;
        }

        return $"{first} / {second}";
    }

    private static bool IsRenderDeviceActive(string outputDeviceId)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using MMDevice device = enumerator.GetDevice(outputDeviceId);
            return device.DataFlow == DataFlow.Render && device.State == DeviceState.Active;
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "出力デバイス（{0}）の状態確認に失敗しました。", outputDeviceId);
            return false;
        }
    }

    private static MMDevice ResolveMmDeviceOrDefault(MMDeviceEnumerator enumerator, string? outputDeviceId)
    {
        if (!string.IsNullOrWhiteSpace(outputDeviceId))
        {
            MMDevice? device = null;
            try
            {
                device = enumerator.GetDevice(outputDeviceId);
                if (device.DataFlow == DataFlow.Render && device.State == DeviceState.Active)
                {
                    MMDevice activeDevice = device;
                    device = null;
                    return activeDevice;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "指定された出力デバイス（{0}）の取得に失敗したため、システム既定デバイスへフォールバックします。", outputDeviceId);
            }
            finally
            {
                device?.Dispose();
            }
        }

        return enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
    }

    private static IWavePlayer CreateWasapiOutForDevice(AudioClientShareMode shareMode, string? outputDeviceId, int latencyMs)
    {
        if (string.IsNullOrWhiteSpace(outputDeviceId))
        {
            return new WasapiOut(shareMode, useEventSync: true, latency: latencyMs);
        }

        MMDevice? device = null;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            device = enumerator.GetDevice(outputDeviceId);
            if (device.DataFlow != DataFlow.Render || device.State != DeviceState.Active)
            {
                throw new InvalidOperationException($"指定された出力デバイスは再生用アクティブ状態ではありません（DataFlow={device.DataFlow}, State={device.State}）。");
            }

            var wasapiOut = new WasapiOut(device, shareMode, useEventSync: true, latency: latencyMs);
            MMDevice ownedDevice = device;
            device = null;
            return new OwnedDeviceWavePlayer(wasapiOut, ownedDevice);
        }
        finally
        {
            device?.Dispose();
        }
    }

    private static IWavePlayer CreateWasapiSharedOutForDevice(string? outputDeviceId, int latencyMs)
    {
        return CreateWasapiOutForDevice(AudioClientShareMode.Shared, outputDeviceId, latencyMs);
    }

    private static IWavePlayer CreateWasapiExclusiveOutForDevice(string? outputDeviceId, int latencyMs)
    {
        return CreateWasapiOutForDevice(AudioClientShareMode.Exclusive, outputDeviceId, latencyMs);
    }

    private static IWavePlayer CreateWaveOutEventForDevice(string? outputDeviceId, int latencyMs)
    {
        int deviceNumber = -1;
        if (!string.IsNullOrWhiteSpace(outputDeviceId))
        {
            deviceNumber = ResolveWaveOutDeviceNumber(outputDeviceId);
        }

        return new WaveOutEvent
        {
            DeviceNumber = deviceNumber,
            DesiredLatency = latencyMs,
            NumberOfBuffers = WaveOutFallbackBuffers
        };
    }

    private static int ResolveWaveOutDeviceNumber(string outputDeviceId)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using MMDevice device = enumerator.GetDevice(outputDeviceId);
            if (device.DataFlow != DataFlow.Render || device.State != DeviceState.Active)
            {
                Logger.Warn("WaveOut 対象デバイス（{0}）が非アクティブのため OS 既定（DeviceNumber=-1）へフォールバックします。", outputDeviceId);
                return -1;
            }

            string friendlyName = device.FriendlyName;
            int count = WaveOut.DeviceCount;
            var productNames = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                productNames.Add(WaveOut.GetCapabilities(i).ProductName ?? string.Empty);
            }

            int matched = MatchWaveOutDeviceNumber(friendlyName, productNames);
            if (matched < 0)
            {
                Logger.Warn(
                    "WaveOut で出力デバイス \"{0}\" に一致するデバイスが見つからないため OS 既定（DeviceNumber=-1）へフォールバックします。",
                    friendlyName);
            }

            return matched;
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "WaveOut デバイス番号の解決に失敗したため OS 既定（DeviceNumber=-1）へフォールバックします。");
            return -1;
        }
    }

    /// <summary>
    /// WASAPI の <c>MMDevice.FriendlyName</c> と WinMM <c>WaveOutCapabilities.ProductName</c>（最大 31 文字切り詰め）を照合し、
    /// 対応する <c>DeviceNumber</c> を返します（一致なし時は <c>-1</c>）
    /// </summary>
    /// <param name="friendlyName">WASAPI デバイスのフレンドリ名</param>
    /// <param name="productNames">WaveOut デバイス番号順の製品名一覧</param>
    /// <returns>一致した 0 始まりのデバイス番号（不一致時は -1）</returns>
    internal static int MatchWaveOutDeviceNumber(string? friendlyName, IReadOnlyList<string> productNames)
    {
        if (string.IsNullOrWhiteSpace(friendlyName) || productNames.Count == 0)
        {
            return -1;
        }

        string normalizedFriendly = friendlyName.Trim();

        // 1. 完全一致（大文字小文字無視）
        for (int i = 0; i < productNames.Count; i++)
        {
            string candidate = (productNames[i] ?? string.Empty).Trim();
            if (candidate.Length > 0 && string.Equals(normalizedFriendly, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        // 2. WinMM 31文字切り詰めを考慮した前方一致（最長一致優先）
        int bestIndex = -1;
        int bestLength = -1;
        for (int i = 0; i < productNames.Count; i++)
        {
            string candidate = (productNames[i] ?? string.Empty).Trim();
            if (candidate.Length == 0)
            {
                continue;
            }

            if (normalizedFriendly.StartsWith(candidate, StringComparison.OrdinalIgnoreCase)
                || candidate.StartsWith(normalizedFriendly, StringComparison.OrdinalIgnoreCase))
            {
                if (candidate.Length > bestLength)
                {
                    bestLength = candidate.Length;
                    bestIndex = i;
                }
            }
        }

        return bestIndex;
    }

    /// <summary>
    /// <see cref="WasapiOut"/> とともに明示取得した <see cref="MMDevice"/> の破棄寿命を一元管理するラッパー
    /// </summary>
    private sealed class OwnedDeviceWavePlayer : IWavePlayer
    {
        private readonly IWavePlayer _inner;
        private readonly MMDevice _ownedDevice;
        private int _disposed;

        public OwnedDeviceWavePlayer(IWavePlayer inner, MMDevice ownedDevice)
        {
            _inner = inner;
            _ownedDevice = ownedDevice;
        }

        public float Volume
        {
            get => _inner.Volume;
            set => _inner.Volume = value;
        }

        public NAudio.Wave.PlaybackState PlaybackState => _inner.PlaybackState;

        public WaveFormat OutputWaveFormat => _inner.OutputWaveFormat;

        public event EventHandler<StoppedEventArgs>? PlaybackStopped
        {
            add => _inner.PlaybackStopped += value;
            remove => _inner.PlaybackStopped -= value;
        }

        public void Init(IWaveProvider waveProvider) => _inner.Init(waveProvider);

        public void Play() => _inner.Play();

        public void Pause() => _inner.Pause();

        public void Stop() => _inner.Stop();

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                _inner.Dispose();
            }
            finally
            {
                try
                {
                    _ownedDevice.Dispose();
                }
                catch
                {
                    // デバイス解放時の二次例外は無視
                }
            }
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

    private static IWavePlayer WrapExclusiveDevice(IWavePlayer device)
    {
        return device is WasapiExclusiveWavePlayer
            ? device
            : new WasapiExclusiveWavePlayer(device);
    }

    private static IWavePlayer CreateDefaultWasapiExclusiveOut(int latencyMs)
    {
        return new WasapiOut(AudioClientShareMode.Exclusive, useEventSync: true, latency: latencyMs);
    }
}
