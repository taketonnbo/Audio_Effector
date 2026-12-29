using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// イコライザープリセットの JSON シリアライズ／デシリアライズを担当するサービス
/// </summary>
public static class EqualizerPresetTransferService
{
    private static readonly JsonSerializerOptions SerializeOptions = new()
    {
        WriteIndented = true
    };

    private static readonly JsonSerializerOptions DeserializeOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// 指定されたプリセット一覧を JSON 文字列へシリアライズします
    /// </summary>
    /// <param name="presets">書き出し対象プリセット一覧</param>
    /// <param name="preampDb">任意のプリアンプゲイン（dB）</param>
    /// <returns>整形済み JSON 文字列</returns>
    public static string SerializeToJson(IEnumerable<EqualizerPreset> presets, float? preampDb = null)
    {
        ArgumentNullException.ThrowIfNull(presets);
        var document = new EqualizerPresetTransferDocument
        {
            Version = 1,
            Presets = presets.Select(p => EqualizerPresetTransferEntry.FromEntity(p, preampDb)).ToList()
        };

        return JsonSerializer.Serialize(document, SerializeOptions);
    }

    /// <summary>
    /// JSON 文字列からプリセットエントリ一覧を解析します（ラッパー形式・配列形式・単一オブジェクト形式に対応）
    /// </summary>
    /// <param name="json">入力 JSON 文字列</param>
    /// <returns>解析結果または日本語エラーメッセージを含む <see cref="Result{T}"/></returns>
    public static Result<IReadOnlyList<EqualizerPresetTransferEntry>> DeserializeFromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Result.Failure<IReadOnlyList<EqualizerPresetTransferEntry>>("JSON ファイルの内容が空です。");
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            List<EqualizerPresetTransferEntry> rawEntries;

            if (root.ValueKind == JsonValueKind.Array)
            {
                rawEntries = JsonSerializer.Deserialize<List<EqualizerPresetTransferEntry>>(json, DeserializeOptions) ?? [];
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                if (TryGetPropertyIgnoreCase(root, "Presets", out _))
                {
                    var container = JsonSerializer.Deserialize<EqualizerPresetTransferDocument>(json, DeserializeOptions);
                    rawEntries = container?.Presets ?? [];
                }
                else if (TryGetPropertyIgnoreCase(root, "GainsDb", out _))
                {
                    var single = JsonSerializer.Deserialize<EqualizerPresetTransferEntry>(json, DeserializeOptions);
                    rawEntries = single != null ? [single] : [];
                }
                else
                {
                    return Result.Failure<IReadOnlyList<EqualizerPresetTransferEntry>>(
                        "プリセット JSON の形式が不正です（Presets または GainsDb 項目が見つかりません）。");
                }
            }
            else
            {
                return Result.Failure<IReadOnlyList<EqualizerPresetTransferEntry>>("プリセット JSON のルート形式が不正です。");
            }

            var validEntries = new List<EqualizerPresetTransferEntry>();
            foreach (var entry in rawEntries)
            {
                if (entry == null || entry.GainsDb == null || entry.GainsDb.Count == 0)
                {
                    continue;
                }

                entry.Name = string.IsNullOrWhiteSpace(entry.Name) ? "Imported Preset" : entry.Name.Trim();
                if (entry.PreampDb.HasValue)
                {
                    entry.PreampDb = EqualizerSettings.NormalizePreampDb(entry.PreampDb.Value);
                }

                validEntries.Add(entry);
            }

            if (validEntries.Count == 0)
            {
                return Result.Failure<IReadOnlyList<EqualizerPresetTransferEntry>>(
                    "取り込み可能なイコライザープリセットが見つかりませんでした。");
            }

            return Result.Success<IReadOnlyList<EqualizerPresetTransferEntry>>(validEntries);
        }
        catch (JsonException)
        {
            return Result.Failure<IReadOnlyList<EqualizerPresetTransferEntry>>(
                "JSON ファイルの解析に失敗しました。ファイルが破損しているか、正しい JSON 形式ではありません。");
        }
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement element, string propertyName, out JsonElement value)
    {
        foreach (JsonProperty prop in element.EnumerateObject())
        {
            if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}

/// <summary>
/// JSON インポート／エクスポート用の単一プリセットエントリ
/// </summary>
public sealed class EqualizerPresetTransferEntry
{
    /// <summary>
    /// プリセットID（未設定・旧形式 JSON 読み込み時は null）
    /// </summary>
    public Guid? Id { get; set; }

    /// <summary>
    /// プリセット名
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 10 バンドのゲイン配列（dB）
    /// </summary>
    public List<float> GainsDb { get; set; } = [];

    /// <summary>
    /// 任意のプリアンプゲイン（dB）
    /// </summary>
    public float? PreampDb { get; set; }

    /// <summary>
    /// <see cref="EqualizerPreset"/> から転送エントリを生成します
    /// </summary>
    /// <param name="preset">対象プリセット</param>
    /// <param name="preampDb">任意のプリアンプゲイン（dB）</param>
    /// <returns>転送エントリ</returns>
    public static EqualizerPresetTransferEntry FromEntity(EqualizerPreset preset, float? preampDb = null)
    {
        ArgumentNullException.ThrowIfNull(preset);
        float? effectivePreamp = preampDb ?? preset.PreampDb;
        return new EqualizerPresetTransferEntry
        {
            Id = preset.Id.Value,
            Name = preset.Name,
            GainsDb = preset.Bands.Select(b => b.Gain.Value).ToList(),
            PreampDb = effectivePreamp.HasValue ? EqualizerSettings.NormalizePreampDb(effectivePreamp.Value) : null
        };
    }

    /// <summary>
    /// 転送エントリを標準 10 バンドのカスタム <see cref="EqualizerPreset"/> へ変換します
    /// </summary>
    /// <param name="overrideName">上書き指定するプリセット名（省略時は <see cref="Name"/> を使用）</param>
    /// <param name="preserveId">有効な <see cref="Id"/> を保持する場合は true、新規 ID を採番する場合は false</param>
    /// <returns>変換された <see cref="EqualizerPreset"/></returns>
    public EqualizerPreset ToEntity(string? overrideName = null, bool preserveId = true)
    {
        string safeName = string.IsNullOrWhiteSpace(overrideName)
            ? (string.IsNullOrWhiteSpace(Name) ? "Imported Preset" : Name.Trim())
            : overrideName.Trim();

        var bands = new FrequencyBand[EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Length];
        for (int i = 0; i < bands.Length; i++)
        {
            float rawGain = i < GainsDb.Count && float.IsFinite(GainsDb[i]) ? GainsDb[i] : 0.0f;
            float clamped = Math.Clamp(rawGain, -10.0f, 10.0f);
            bands[i] = new FrequencyBand(EqualizerPreset.STANDARD_10_BAND_FREQUENCIES[i], Gain.FromDecibels(clamped));
        }

        EqualizerPresetId presetId = preserveId && Id.HasValue && Id.Value != Guid.Empty
            ? EqualizerPresetId.From(Id.Value)
            : EqualizerPresetId.New();

        return new EqualizerPreset(presetId, safeName, bands, isCustom: true, preampDb: PreampDb);
    }
}

/// <summary>
/// JSON ファイルのルートコンテナ形式
/// </summary>
public sealed class EqualizerPresetTransferDocument
{
    /// <summary>
    /// スキーマバージョン
    /// </summary>
    public int Version { get; set; } = 1;

    /// <summary>
    /// プリセット一覧
    /// </summary>
    public List<EqualizerPresetTransferEntry> Presets { get; set; } = [];
}
