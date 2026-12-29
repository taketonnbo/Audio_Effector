using System.ComponentModel;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.McpServer.Dtos;
using AudioEffector.McpServer.Gateways;
using AudioEffector.McpServer.Protocol;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AudioEffector.McpServer.Tools;

/// <summary>
/// 10 バンドイコライザーのプリセット一覧参照・状態取得・リアルタイム適用・カスタムプリセット保存／削除を行う MCP ツール群です。
/// </summary>
[McpServerToolType]
public sealed class EqualizerTools
{
    private const int MAX_PRESET_NAME_LENGTH = 100;

    private static readonly string[] SetBandsTargetParameters =
        ["bandGains", "bandIndex", "bandGainDb", "enabled", "preampDb", "limiterEnabled"];

    private static readonly string[] SingleBandPairParameters = ["bandIndex", "bandGainDb"];
    private static readonly string[] MutuallyExclusiveBandParameters = ["bandGains", "bandIndex", "bandGainDb"];

    private static readonly Action<ILogger, Exception?> LogWpfNotRunningOnPresetSyncDelegate =
        LoggerMessage.Define(
            LogLevel.Debug,
            new EventId(3301, "EqualizerPresetSyncWpfNotRunning"),
            "Audio Effector 本体が未起動のためイコライザープリセット画面同期通知をスキップしました。");

    private static readonly Action<ILogger, string?, Exception?> LogPresetSyncFailedDelegate =
        LoggerMessage.Define<string?>(
            LogLevel.Warning,
            new EventId(3302, "EqualizerPresetSyncFailed"),
            "イコライザープリセット永続化後の WPF 画面同期通知に失敗しました（ErrorCode: {ErrorCode}）。永続化自体は完了しています。");

    private readonly EqualizerApplicationService _equalizerService;
    private readonly IPlaybackControlGateway _playbackGateway;
    private readonly ILogger<EqualizerTools> _logger;
    private readonly IDataDirectoryProvider? _dataDirectoryProvider;

    /// <summary>
    /// <see cref="EqualizerTools"/> の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="equalizerService">イコライザーアプリケーションサービス。</param>
    /// <param name="playbackGateway">再生・イコライザーリアルタイム制御ゲートウェイ。</param>
    /// <param name="logger">診断ロガー。</param>
    /// <param name="dataDirectoryProvider">データ保存先ディレクトリ解決プロバイダ（カスタム <c>--data-dir</c> 判定用、任意）。</param>
    public EqualizerTools(
        EqualizerApplicationService equalizerService,
        IPlaybackControlGateway playbackGateway,
        ILogger<EqualizerTools> logger,
        IDataDirectoryProvider? dataDirectoryProvider = null)
    {
        ArgumentNullException.ThrowIfNull(equalizerService);
        ArgumentNullException.ThrowIfNull(playbackGateway);
        ArgumentNullException.ThrowIfNull(logger);

        _equalizerService = equalizerService;
        _playbackGateway = playbackGateway;
        _logger = logger;
        _dataDirectoryProvider = dataDirectoryProvider;
    }

    /// <summary>
    /// 利用可能なすべてのイコライザープリセット（組み込み 9 種＋カスタムプリセット）一覧と 10 バンドゲインを取得します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>プリセット一覧を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "list_equalizer_presets")]
    [Description("Audio Effector で利用可能なイコライザープリセット一覧（組み込みプリセットおよびカスタムプリセット）と各プリセットの 10 バンド周波数・ゲイン（dB）を取得します（読み取り専用・Audio Effector 本体未起動でも利用可能）。")]
    public async Task<CallToolResult> ListEqualizerPresetsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            IReadOnlyList<EqualizerPreset> presets = await _equalizerService
                .GetPresetsAsync(cancellationToken)
                .ConfigureAwait(false);

            List<EqualizerPresetSummaryDto> summaries = presets
                .Select(EqualizerPresetSummaryDto.FromEntity)
                .ToList();

            int customCount = summaries.Count(p => p.IsCustom);
            int builtInCount = summaries.Count - customCount;

            var response = new ListEqualizerPresetsResponse(
                TotalCount: summaries.Count,
                BuiltInCount: builtInCount,
                CustomCount: customCount,
                Presets: summaries);

            return McpResponseFormatter.Success(response);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 起動中の Audio Effector の現在のイコライザー状態（適用中プリセット・10 バンドゲイン・バイパス・プリアンプ・リミッター）を取得します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>現在のイコライザー状態を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "get_equalizer_state")]
    [Description("起動中の Audio Effector の現在のイコライザー状態（適用中プリセット名・カスタム判定・10 バンド周波数とゲイン・有効/バイパス・プリアンプ dB・ソフトリミッター有効状態）を取得します（読み取り専用・副作用なし）。Audio Effector 本体が未起動の場合は、先に launch_app（例: mode: \"mini_player\"）で起動してから再実行してください。")]
    public async Task<CallToolResult> GetEqualizerStateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            PlaybackControlResult<EqualizerStateResponse> result = await _playbackGateway
                .GetEqualizerStateAsync(cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 指定したプリセット名（大文字・小文字区別なし完全一致）を起動中の Audio Effector 本体へリアルタイム適用します。
    /// </summary>
    /// <param name="presetName">適用するプリセット名（例: <c>Jazz</c>, <c>Rock</c>, カスタムプリセット名）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>適用後のイコライザー状態を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "apply_equalizer_preset")]
    [Description("指定したイコライザープリセット名（大文字・小文字区別なし完全一致）を起動中の Audio Effector 本体へリアルタイム適用し、オーディオ出力とイコライザー画面を同期します。現在の再生やウィンドウ状態は中断しません。事前に list_equalizer_presets で利用可能なプリセット名を確認できます。Audio Effector 本体が未起動の場合は、先に launch_app で起動してから再実行してください。")]
    public async Task<CallToolResult> ApplyEqualizerPresetAsync(
        [Description("適用するプリセット名（必須、大文字・小文字区別なし完全一致。例: \"Jazz\", \"Bass Boost\"）")] string presetName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(presetName))
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "presetName を指定してください。",
                new { parameter = "presetName" });
        }

        try
        {
            PlaybackControlResult<EqualizerStateResponse> result = await _playbackGateway
                .ApplyEqualizerPresetAsync(presetName.Trim(), cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 起動中の Audio Effector 本体へ 10 バンドゲイン配列・個別バンド・バイパス・プリアンプ・リミッター設定をリアルタイム適用します。
    /// </summary>
    /// <param name="bandGains">10 バンドすべてのゲイン値配列（dB、-12.0〜+12.0。31.25Hz〜16kHz 順、任意）。</param>
    /// <param name="bandIndex">個別バンド調整時のバンドインデックス（0〜9。<paramref name="bandGainDb"/> と同時指定、任意）。</param>
    /// <param name="bandGainDb">個別バンド調整時のゲイン値（dB、-12.0〜+12.0。<paramref name="bandIndex"/> と同時指定、任意）。</param>
    /// <param name="enabled">イコライザーの有効（<see langword="true"/>）／バイパス（<see langword="false"/>）状態（省略時は現在値を維持）。</param>
    /// <param name="preampDb">プリアンプゲイン（dB、-12.0〜+12.0。省略時は現在値を維持）。</param>
    /// <param name="limiterEnabled">出力ソフトリミッターの有効／無効（省略時は現在値を維持）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>適用後のイコライザー状態を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "set_equalizer_bands")]
    [Description("起動中の Audio Effector の 10 バンドイコライザーへ、全 10 バンドゲイン配列（bandGains）または単一バンド指定（bandIndex + bandGainDb）、および任意のバイパス（enabled）・プリアンプ（preampDb）・ソフトリミッター（limiterEnabled）をリアルタイム適用します。再生やウィンドウ状態は中断しません。Audio Effector 本体が未起動の場合は、先に launch_app で起動してから再実行してください。")]
    public async Task<CallToolResult> SetEqualizerBandsAsync(
        [Description("10 バンドすべてのゲイン配列（dB、-12.0〜+12.0、31.25/62.5/125/250/500/1000/2000/4000/8000/16000Hz 順。bandIndex と同時指定不可）")] float[]? bandGains = null,
        [Description("個別バンド調整時のバンドインデックス（0〜9。bandGainDb と必ずセットで指定）")] int? bandIndex = null,
        [Description("個別バンド調整時のゲイン値（dB、-12.0〜+12.0。bandIndex と必ずセットで指定）")] float? bandGainDb = null,
        [Description("イコライザーの有効（true）／バイパス（false）状態（任意）")] bool? enabled = null,
        [Description("プリアンプゲイン（dB、-12.0〜+12.0、任意）")] float? preampDb = null,
        [Description("出力ソフトリミッターの有効／無効（任意）")] bool? limiterEnabled = null,
        CancellationToken cancellationToken = default)
    {
        bool hasBandGains = bandGains is not null;
        bool hasBandIndex = bandIndex.HasValue;
        bool hasBandGainDb = bandGainDb.HasValue;
        bool hasEnabled = enabled.HasValue;
        bool hasPreamp = preampDb.HasValue;
        bool hasLimiter = limiterEnabled.HasValue;

        if (!hasBandGains && !hasBandIndex && !hasBandGainDb && !hasEnabled && !hasPreamp && !hasLimiter)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "bandGains、bandIndex/bandGainDb、enabled、preampDb、limiterEnabled のいずれか 1 つ以上を指定してください。",
                new { parameters = SetBandsTargetParameters });
        }

        if (hasBandIndex != hasBandGainDb)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "bandIndex と bandGainDb は両方同時に指定してください。",
                new { parameters = SingleBandPairParameters });
        }

        if (hasBandGains && hasBandIndex)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "bandGains と bandIndex/bandGainDb は同時に指定できません。どちらか一方を指定してください。",
                new { parameters = MutuallyExclusiveBandParameters });
        }

        int expectedBandCount = EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Length;
        if (hasBandGains)
        {
            CallToolResult? bandGainsError = ValidateBandGainsArray(bandGains!, expectedBandCount);
            if (bandGainsError is not null)
            {
                return bandGainsError;
            }
        }

        if (hasBandIndex)
        {
            if (bandIndex!.Value < 0 || bandIndex.Value >= expectedBandCount)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    $"bandIndex は 0〜{expectedBandCount - 1} の範囲で指定してください。",
                    new { parameter = "bandIndex", min = 0, max = expectedBandCount - 1 });
            }

            if (!float.IsFinite(bandGainDb!.Value)
                || bandGainDb.Value < Gain.MIN_GAIN_DB
                || bandGainDb.Value > Gain.MAX_GAIN_DB)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    $"bandGainDb は {Gain.MIN_GAIN_DB:F1}〜{Gain.MAX_GAIN_DB:F1} dB の範囲で指定してください。",
                    new { parameter = "bandGainDb", min = Gain.MIN_GAIN_DB, max = Gain.MAX_GAIN_DB });
            }
        }

        if (hasPreamp
            && (!float.IsFinite(preampDb!.Value)
                || preampDb.Value < EqualizerSettings.MinPreampDb
                || preampDb.Value > EqualizerSettings.MaxPreampDb))
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                $"preampDb は {EqualizerSettings.MinPreampDb:F1}〜{EqualizerSettings.MaxPreampDb:F1} dB の範囲で指定してください。",
                new { parameter = "preampDb", min = EqualizerSettings.MinPreampDb, max = EqualizerSettings.MaxPreampDb });
        }

        try
        {
            PlaybackControlResult<EqualizerStateResponse> result = await _playbackGateway
                .SetEqualizerBandsAsync(
                    bandGains,
                    bandIndex,
                    bandGainDb,
                    enabled,
                    preampDb,
                    limiterEnabled,
                    cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 指定したプリセット名と 10 バンドゲインおよび任意プリアンプ値をカスタムプリセットとして <c>presets.json</c> へ保存します。
    /// </summary>
    /// <param name="name">保存するカスタムプリセット名（組み込みプリセット名は上書き不可）。</param>
    /// <param name="bandGains">10 バンドのゲイン値配列（dB、-12.0〜+12.0）。</param>
    /// <param name="preampDb">任意のプリアンプゲイン（dB、-12.0〜+12.0。省略時は未設定）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>保存結果およびプリセット情報を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "save_equalizer_preset")]
    [Description("指定したプリセット名と 10 バンドゲイン配列（-12.0〜+12.0 dB）および任意プリアンプゲイン（-12.0〜+12.0 dB）をカスタムプリセットとしてプロセス間ファイルロック付きで presets.json へ保存します（Audio Effector 本体未起動でも利用可能）。組み込みプリセット名の上書きは禁止されており、同名のカスタムプリセットが存在する場合は上書き更新します。")]
    public async Task<CallToolResult> SaveEqualizerPresetAsync(
        [Description("保存するカスタムプリセット名（必須、1〜100文字、組み込みプリセット名は指定不可）")] string name,
        [Description("10 バンドのゲイン配列（必須、要素数 10、各値 -12.0〜+12.0 dB、31.25Hz〜16kHz 順）")] float[] bandGains,
        [Description("カスタムプリセットへ保存するプリアンプゲイン（任意、-12.0〜+12.0 dB）")] float? preampDb = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "name を指定してください。",
                new { parameter = "name" });
        }

        string trimmedName = name.Trim();
        if (trimmedName.Length > MAX_PRESET_NAME_LENGTH)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                $"name は {MAX_PRESET_NAME_LENGTH} 文字以内で指定してください。",
                new { parameter = "name", maxLength = MAX_PRESET_NAME_LENGTH });
        }

        int expectedBandCount = EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Length;
        if (bandGains is null)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                $"bandGains は {expectedBandCount} 要素の配列で指定してください。",
                new { parameter = "bandGains", expectedLength = expectedBandCount });
        }

        CallToolResult? bandGainsError = ValidateBandGainsArray(bandGains, expectedBandCount);
        if (bandGainsError is not null)
        {
            return bandGainsError;
        }

        if (preampDb.HasValue && (!float.IsFinite(preampDb.Value) || preampDb.Value < EqualizerSettings.MinPreampDb || preampDb.Value > EqualizerSettings.MaxPreampDb))
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                $"preampDb は {EqualizerSettings.MinPreampDb:F1}〜{EqualizerSettings.MaxPreampDb:F1} dB の範囲で指定してください。",
                new { parameter = "preampDb", min = EqualizerSettings.MinPreampDb, max = EqualizerSettings.MaxPreampDb });
        }

        try
        {
            IReadOnlyList<EqualizerPreset> existingPresets = await _equalizerService
                .GetPresetsAsync(cancellationToken)
                .ConfigureAwait(false);

            bool isBuiltIn = existingPresets.Any(
                p => !p.IsCustom && string.Equals(p.Name, trimmedName, StringComparison.OrdinalIgnoreCase));

            if (isBuiltIn)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    "組み込みプリセットと同名では保存できません。別のカスタムプリセット名を指定してください。",
                    new { parameter = "name", reason = "BUILTIN_PRESET_PROTECTED" });
            }

            bool overwritten = existingPresets.Any(
                p => p.IsCustom && string.Equals(p.Name, trimmedName, StringComparison.OrdinalIgnoreCase));

            EqualizerPreset preset = EqualizerPreset.Create10Band(trimmedName, bandGains, isCustom: true, preampDb: preampDb);
            await _equalizerService
                .SaveCustomPresetAsync(preset, cancellationToken)
                .ConfigureAwait(false);

            await NotifyEqualizerPresetsChangedBestEffortAsync(cancellationToken).ConfigureAwait(false);

            var response = new SaveEqualizerPresetResponse(
                Overwritten: overwritten,
                Preset: EqualizerPresetSummaryDto.FromEntity(preset));

            return McpResponseFormatter.Success(response);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 指定したカスタムプリセットを <c>presets.json</c> から削除します。
    /// </summary>
    /// <param name="name">削除対象のカスタムプリセット名（大文字・小文字区別なし完全一致）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>削除結果を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "delete_equalizer_preset")]
    [Description("指定したカスタムプリセットをプロセス間ファイルロック付きで presets.json から削除します（Audio Effector 本体未起動でも利用可能）。組み込みプリセットは削除できません。")]
    public async Task<CallToolResult> DeleteEqualizerPresetAsync(
        [Description("削除対象のカスタムプリセット名（必須、大文字・小文字区別なし完全一致）")] string name,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "name を指定してください。",
                new { parameter = "name" });
        }

        string trimmedName = name.Trim();

        try
        {
            IReadOnlyList<EqualizerPreset> existingPresets = await _equalizerService
                .GetPresetsAsync(cancellationToken)
                .ConfigureAwait(false);

            bool isBuiltIn = existingPresets.Any(
                p => !p.IsCustom && string.Equals(p.Name, trimmedName, StringComparison.OrdinalIgnoreCase));

            if (isBuiltIn)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    "組み込みプリセットは削除できません。",
                    new { parameter = "name", reason = "BUILTIN_PRESET_PROTECTED" });
            }

            EqualizerPreset? matchedCustom = existingPresets.FirstOrDefault(
                p => p.IsCustom && string.Equals(p.Name, trimmedName, StringComparison.OrdinalIgnoreCase));

            if (matchedCustom is null)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.NOT_FOUND,
                    McpErrorMapper.GetPublicMessage(McpErrorCodes.NOT_FOUND),
                    new { parameter = "name" });
            }

            bool deleted = await _equalizerService
                .DeleteCustomPresetAsync(matchedCustom.Name, cancellationToken)
                .ConfigureAwait(false);

            if (!deleted)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.NOT_FOUND,
                    McpErrorMapper.GetPublicMessage(McpErrorCodes.NOT_FOUND),
                    new { parameter = "name" });
            }

            await NotifyEqualizerPresetsChangedBestEffortAsync(cancellationToken).ConfigureAwait(false);

            var response = new DeleteEqualizerPresetResponse(
                Deleted: true,
                DeletedPresetName: matchedCustom.Name);

            return McpResponseFormatter.Success(response);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    private async Task NotifyEqualizerPresetsChangedBestEffortAsync(CancellationToken cancellationToken)
    {
        if (_dataDirectoryProvider is { IsCustomDirectory: true })
        {
            return;
        }

        try
        {
            PlaybackControlResult<bool> result = await _playbackGateway
                .NotifyEqualizerPresetsChangedAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                if (string.Equals(result.ErrorCode, McpErrorCodes.WPF_APP_NOT_RUNNING, StringComparison.Ordinal))
                {
                    LogWpfNotRunningOnPresetSyncDelegate(_logger, null);
                }
                else
                {
                    LogPresetSyncFailedDelegate(_logger, result.ErrorCode, null);
                }
            }
        }
        catch (Exception ex)
        {
            LogPresetSyncFailedDelegate(_logger, McpErrorCodes.IPC_CONNECTION_FAILED, ex);
        }
    }

    private static CallToolResult? ValidateBandGainsArray(float[] bandGains, int expectedBandCount)
    {
        if (bandGains.Length != expectedBandCount)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                $"bandGains は {expectedBandCount} 要素の配列で指定してください。",
                new { parameter = "bandGains", expectedLength = expectedBandCount, actualLength = bandGains.Length });
        }

        for (int i = 0; i < bandGains.Length; i++)
        {
            float gain = bandGains[i];
            if (!float.IsFinite(gain) || gain < Gain.MIN_GAIN_DB || gain > Gain.MAX_GAIN_DB)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    $"bandGains[{i}] は {Gain.MIN_GAIN_DB:F1}〜{Gain.MAX_GAIN_DB:F1} dB の範囲で指定してください。",
                    new { parameter = "bandGains", index = i, min = Gain.MIN_GAIN_DB, max = Gain.MAX_GAIN_DB });
            }
        }

        return null;
    }

    private static CallToolResult FormatGatewayResult<T>(PlaybackControlResult<T> result)
    {
        if (result.IsSuccess && result.Value is not null)
        {
            return McpResponseFormatter.Success(result.Value);
        }

        string errorCode = string.IsNullOrWhiteSpace(result.ErrorCode)
            ? McpErrorCodes.INTERNAL_ERROR
            : result.ErrorCode;
        string errorMessage = string.IsNullOrWhiteSpace(result.ErrorMessage)
            ? McpErrorMapper.GetPublicMessage(errorCode)
            : result.ErrorMessage;

        return McpResponseFormatter.Error(errorCode, errorMessage, result.Details);
    }
}
