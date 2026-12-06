using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using AudioEffector.Application.Settings;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Application.Common;

/// <summary>アプリ設定とキー別設定を独立して保持する保存形式</summary>
public sealed class SettingsFileDocument
{
    /// <summary>
    /// 設定ファイル保存用の JSON シリアライズオプション（計算プロパティの読み取り専用出力を抑止し、Enum の数値／文字列両形式の読み込みと数値形式出力を維持）
    /// </summary>
    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        IgnoreReadOnlyProperties = true,
        Converters =
        {
            new FolderPathJsonConverter(),
            new FlexibleEnumJsonConverterFactory(),
        },
    };

    /// <summary>アプリケーション全体の設定（既存フラット JSON 形式互換 DTO）</summary>
    public SettingsFileDto Settings { get; set; } = new();

    /// <summary>プリセットなどのキー別設定</summary>
    public Dictionary<string, string> Values { get; set; } = new();

    /// <summary>
    /// ドキュメントから Domain 層の不変 <see cref="AppSettings"/> を抽出します
    /// </summary>
    /// <returns>正規化済みの不変 <see cref="AppSettings"/></returns>
    public AppSettings ToDomainSettings() => (Settings ?? new SettingsFileDto()).ToDomainSettings();

    /// <summary>
    /// ドキュメントから Application 層の不変 <see cref="SystemAppSettings"/> を抽出します
    /// </summary>
    /// <returns>正規化済みの不変 <see cref="SystemAppSettings"/></returns>
    public SystemAppSettings ToSystemSettings() => (Settings ?? new SettingsFileDto()).ToSystemSettings();

    /// <summary>
    /// Domain 層の <see cref="AppSettings"/> をドキュメントへ反映します（システム運用設定・キー別設定は保持します）
    /// </summary>
    /// <param name="domainSettings">反映元のドメイン設定</param>
    public void ApplyDomainSettings(AppSettings domainSettings)
    {
        Settings ??= new SettingsFileDto();
        Settings.ApplyDomainSettings(domainSettings);
    }

    /// <summary>
    /// Application 層の <see cref="SystemAppSettings"/> をドキュメントへ反映します（ドメイン設定・キー別設定は保持します）
    /// </summary>
    /// <param name="systemSettings">反映元のシステム運用設定</param>
    public void ApplySystemSettings(SystemAppSettings systemSettings)
    {
        Settings ??= new SettingsFileDto();
        Settings.ApplySystemSettings(systemSettings);
    }

    /// <summary>旧形式のアプリ設定または文字列辞書も読み込みます</summary>
    /// <param name="json">設定ファイルの内容</param>
    /// <returns>両方の設定を保持するドキュメント</returns>
    public static SettingsFileDocument Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("設定にはJSONオブジェクトが必要です。");
        }

        if (root.TryGetProperty(nameof(Settings), out var settings) && settings.ValueKind == JsonValueKind.Object)
        {
            var parsed = root.Deserialize<SettingsFileDocument>(SerializerOptions)!;
            if (parsed.Values == null)
            {
                throw new JsonException("キー別設定を読み込めません。");
            }

            parsed.Settings ??= new SettingsFileDto();
            return parsed;
        }

        if (root.EnumerateObject().All(p => p.Value.ValueKind == JsonValueKind.String))
        {
            return new SettingsFileDocument { Values = root.Deserialize<Dictionary<string, string>>(SerializerOptions)! };
        }

        return new SettingsFileDocument { Settings = root.Deserialize<SettingsFileDto>(SerializerOptions) ?? new SettingsFileDto() };
    }

    /// <summary>
    /// Enum を数値・文字列の双方から安全に読み込み、書き出し時は既存互換の数値形式で出力する JSON コンバーターファクトリ
    /// </summary>
    private sealed class FlexibleEnumJsonConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        {
            Type converterType = typeof(FlexibleEnumJsonConverter<>).MakeGenericType(typeToConvert);
            return (JsonConverter)Activator.CreateInstance(converterType)!;
        }
    }

    private sealed class FlexibleEnumJsonConverter<TEnum> : JsonConverter<TEnum>
        where TEnum : struct, Enum
    {
        public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int intValue))
            {
                return (TEnum)Enum.ToObject(typeof(TEnum), intValue);
            }

            if (reader.TokenType == JsonTokenType.String)
            {
                string? text = reader.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    if (Enum.TryParse<TEnum>(text.Trim(), ignoreCase: true, out TEnum parsed))
                    {
                        return parsed;
                    }

                    if (int.TryParse(text.Trim(), out int parsedInt))
                    {
                        return (TEnum)Enum.ToObject(typeof(TEnum), parsedInt);
                    }
                }

                return default;
            }

            if (reader.TokenType == JsonTokenType.Null)
            {
                return default;
            }

            throw new JsonException($"列挙型 {typeof(TEnum).Name} として読み込めないトークンです: {reader.TokenType}");
        }

        public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
        {
            writer.WriteNumberValue(Convert.ToInt32(value, CultureInfo.InvariantCulture));
        }
    }
}
