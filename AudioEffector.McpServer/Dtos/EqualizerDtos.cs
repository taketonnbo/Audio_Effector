using System.Diagnostics.CodeAnalysis;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Ipc;

namespace AudioEffector.McpServer.Dtos;

/// <summary>
/// イコライザーの 1 バンド（インデックス・中心周波数・ゲイン値）を表す DTO です。
/// </summary>
/// <param name="Index">バンドインデックス（0〜9）。</param>
/// <param name="FrequencyHz">中心周波数（Hz）。</param>
/// <param name="GainDb">ゲイン値（dB、-12.0〜+12.0）。</param>
[SuppressMessage("StyleCop.CSharp.DocumentationRules", "SA1649:File name should match first type name", Justification = "カテゴリ単位の DTO 集約ファイル規約（MCPサーバ詳細設計書 5.1 準拠）")]
public sealed record EqualizerBandDto(
    int Index,
    float FrequencyHz,
    float GainDb)
{
    /// <summary>
    /// ドメインの <see cref="FrequencyBand"/> から <see cref="EqualizerBandDto"/> を生成します。
    /// </summary>
    /// <param name="index">バンドインデックス（0〜9）。</param>
    /// <param name="band">ドメインの周波数バンド。</param>
    /// <returns>生成された DTO。</returns>
    public static EqualizerBandDto FromEntity(int index, FrequencyBand band)
    {
        return new EqualizerBandDto(
            Index: index,
            FrequencyHz: band.CenterFrequency,
            GainDb: band.Gain.Value);
    }

    /// <summary>
    /// IPC 応答の <see cref="AppIpcEqualizerBandInfo"/> から <see cref="EqualizerBandDto"/> を生成します。
    /// </summary>
    /// <param name="band">IPC 応答バンド情報。</param>
    /// <returns>生成された DTO。</returns>
    public static EqualizerBandDto FromIpcBandInfo(AppIpcEqualizerBandInfo band)
    {
        ArgumentNullException.ThrowIfNull(band);

        return new EqualizerBandDto(
            Index: band.Index,
            FrequencyHz: band.FrequencyHz,
            GainDb: band.GainDb);
    }
}

/// <summary>
/// イコライザープリセットの要約 DTO です。
/// </summary>
/// <param name="Name">プリセット名。</param>
/// <param name="IsCustom">ユーザー作成のカスタムプリセットかどうか（<see langword="false"/> は組み込みプリセット）。</param>
/// <param name="Bands">10 バンドの周波数・ゲイン一覧。</param>
/// <param name="PreampDb">カスタムプリセットに保存されたプリアンプゲイン（dB、-12.0〜+12.0。組み込みプリセットまたは未設定時は <see langword="null"/>）。</param>
public sealed record EqualizerPresetSummaryDto(
    string Name,
    bool IsCustom,
    IReadOnlyList<EqualizerBandDto> Bands,
    float? PreampDb = null)
{
    /// <summary>
    /// ドメインの <see cref="EqualizerPreset"/> から <see cref="EqualizerPresetSummaryDto"/> を生成します。
    /// </summary>
    /// <param name="preset">ドメインのイコライザープリセット。</param>
    /// <returns>生成された DTO。</returns>
    public static EqualizerPresetSummaryDto FromEntity(EqualizerPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);

        var bands = new List<EqualizerBandDto>(preset.Bands.Count);
        for (int i = 0; i < preset.Bands.Count; i++)
        {
            bands.Add(EqualizerBandDto.FromEntity(i, preset.Bands[i]));
        }

        return new EqualizerPresetSummaryDto(
            Name: preset.Name,
            IsCustom: preset.IsCustom,
            Bands: bands,
            PreampDb: preset.PreampDb);
    }
}

/// <summary>
/// <c>list_equalizer_presets</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="TotalCount">利用可能なプリセット総数。</param>
/// <param name="BuiltInCount">組み込みプリセット件数。</param>
/// <param name="CustomCount">カスタムプリセット件数。</param>
/// <param name="Presets">プリセット一覧（組み込み → カスタムの順）。</param>
public sealed record ListEqualizerPresetsResponse(
    int TotalCount,
    int BuiltInCount,
    int CustomCount,
    IReadOnlyList<EqualizerPresetSummaryDto> Presets);

/// <summary>
/// <c>get_equalizer_state</c>・<c>apply_equalizer_preset</c>・<c>set_equalizer_bands</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="PresetName">現在適用中のプリセット名（カスタムバンド調整時は <c>Custom</c>）。</param>
/// <param name="IsCustom">現在の設定がカスタムプリセットまたは手動調整かどうか。</param>
/// <param name="IsEnabled">イコライザーが有効かどうか（<see langword="false"/> はバイパス状態）。</param>
/// <param name="PreampDb">現在のプリアンプゲイン（dB、-12.0〜+12.0）。</param>
/// <param name="IsLimiterEnabled">ソフトリミッターが有効かどうか。</param>
/// <param name="Bands">現在の 10 バンド周波数・ゲイン一覧。</param>
public sealed record EqualizerStateResponse(
    string PresetName,
    bool IsCustom,
    bool IsEnabled,
    float PreampDb,
    bool IsLimiterEnabled,
    IReadOnlyList<EqualizerBandDto> Bands);

/// <summary>
/// <c>save_equalizer_preset</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="Overwritten">既存の同名カスタムプリセットを上書きしたかどうか。</param>
/// <param name="Preset">保存されたカスタムプリセット情報。</param>
public sealed record SaveEqualizerPresetResponse(
    bool Overwritten,
    EqualizerPresetSummaryDto Preset);

/// <summary>
/// <c>delete_equalizer_preset</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="Deleted">削除が成功したかどうか。</param>
/// <param name="DeletedPresetName">削除されたカスタムプリセット名。</param>
public sealed record DeleteEqualizerPresetResponse(
    bool Deleted,
    string DeletedPresetName);
