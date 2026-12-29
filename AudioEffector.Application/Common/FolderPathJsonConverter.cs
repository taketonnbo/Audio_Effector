using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.Common;

/// <summary>
/// <see cref="FolderPath"/> を既存の JSON 文字列形式（およびオブジェクト形式フォールバック）と相互変換するコンバーター
/// </summary>
public sealed class FolderPathJsonConverter : JsonConverter<FolderPath>
{
    /// <inheritdoc />
    public override FolderPath Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return FolderPath.Empty;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            return FolderPath.FromNullable(reader.GetString());
        }

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            string? value = null;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return FolderPath.FromNullable(value);
                }

                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    string? propertyName = reader.GetString();
                    reader.Read();
                    if (string.Equals(propertyName, nameof(FolderPath.Value), StringComparison.OrdinalIgnoreCase)
                        && reader.TokenType == JsonTokenType.String)
                    {
                        value = reader.GetString();
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
            }
        }

        throw new JsonException($"FolderPath のデシリアライズに対応していないトークン種別です: {reader.TokenType}");
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, FolderPath value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.Value);
    }
}
