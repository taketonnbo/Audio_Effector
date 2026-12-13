using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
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

    private readonly Func<int, IWavePlayer> _wasapiSharedCreator;
    private readonly Func<int, IWavePlayer> _wasapiExclusiveCreator;
    private readonly Func<int, IWavePlayer> _waveOutCreator;
    private readonly Func<IReadOnlyList<WaveFormat>, IReadOnlyList<WaveFormat>?>? _exclusiveFormatFilter;

    /// <summary>
    /// 既定の WASAPI / WaveOutEvent 生成構成で <see cref="AudioOutputFactory"/> を初期化します
    /// </summary>
    public AudioOutputFactory()
        : this(
            CreateDefaultWasapiSharedOut,
            CreateDefaultWasapiExclusiveOut,
            CreateDefaultWaveOutEvent,
            FilterSupportedDefaultExclusiveFormats)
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

    private AudioOutputFactory(
        Func<int, IWavePlayer> wasapiSharedCreator,
        Func<int, IWavePlayer> wasapiExclusiveCreator,
        Func<int, IWavePlayer> waveOutCreator,
        Func<IReadOnlyList<WaveFormat>, IReadOnlyList<WaveFormat>?>? exclusiveFormatFilter)
    {
        _wasapiSharedCreator = wasapiSharedCreator ?? throw new ArgumentNullException(nameof(wasapiSharedCreator));
        _wasapiExclusiveCreator = wasapiExclusiveCreator ?? throw new ArgumentNullException(nameof(wasapiExclusiveCreator));
        _waveOutCreator = waveOutCreator ?? throw new ArgumentNullException(nameof(waveOutCreator));
        _exclusiveFormatFilter = exclusiveFormatFilter;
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

        if (outputMode == AudioOutputMode.WasapiExclusive)
        {
            int effectiveLatency = NormalizeLatencyMs(latencyMs);
            AudioOutputCreationResult? exclusiveResult = TryCreateAndInitExclusiveFromSampleProvider(
                sourceProvider,
                effectiveLatency,
                out string? exclusiveFallbackReason);
            if (exclusiveResult != null)
            {
                return exclusiveResult;
            }

            return CreateAndInitSharedOrWaveOut(
                initAction: device => device.Init(sourceProvider),
                effectiveLatency: effectiveLatency,
                initialFallbackReason: exclusiveFallbackReason);
        }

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

        if (waveProvider is DsdDoPWaveProvider dopProvider)
        {
            return CreateAndInitDoPExclusiveOutputDevice(dopProvider, latencyMs, outputMode);
        }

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
                exclusiveDevice = WrapExclusiveDevice(exclusiveDevice);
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

        return CreateAndInitSharedOrWaveOut(initAction, effectiveLatency, fallbackReason);
    }

    private AudioOutputCreationResult CreateAndInitSharedOrWaveOut(
        Action<IWavePlayer> initAction,
        int effectiveLatency,
        string? initialFallbackReason)
    {
        string? fallbackReason = initialFallbackReason;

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

    private AudioOutputCreationResult? TryCreateAndInitExclusiveFromSampleProvider(
        ISampleProvider sourceProvider,
        int effectiveLatency,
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

            IReadOnlyList<WaveFormat>? supportedFormats = _exclusiveFormatFilter(candidateFormats);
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
                exclusiveDevice = _wasapiExclusiveCreator(effectiveLatency);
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
                    IsFallback: false);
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
        AudioOutputMode outputMode)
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

            IReadOnlyList<WaveFormat>? supportedFormats = _exclusiveFormatFilter(candidateFormats);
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

                exclusiveDevice = _wasapiExclusiveCreator(effectiveLatency);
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
                    IsFallback: false);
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

    private static IReadOnlyList<WaveFormat>? FilterSupportedDefaultExclusiveFormats(IReadOnlyList<WaveFormat> candidates)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using MMDevice device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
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
            Logger.Debug(ex, "既定オーディオデバイスの排他フォーマット事前照会に失敗したため直接試行へ移行します。");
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

    private static IWavePlayer WrapExclusiveDevice(IWavePlayer device)
    {
        return device is WasapiExclusiveWavePlayer
            ? device
            : new WasapiExclusiveWavePlayer(device);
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
