using System;

namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// 音声コンテンツの高速パーシャルハッシュ（SHA-256 16進文字列）を表す不変値オブジェクト
/// </summary>
public readonly record struct AudioContentHash : IEquatable<AudioContentHash>
{
    /// <summary>
    /// SHA-256 16進文字列の期待長（64文字）
    /// </summary>
    public const int EXPECTED_LENGTH = 64;

    /// <summary>
    /// 正規化済みの小文字 SHA-256 16進文字列
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// 指定された SHA-256 16進文字列で AudioContentHash を初期化します
    /// </summary>
    /// <param name="value">64文字の16進ハッシュ文字列</param>
    public AudioContentHash(string value)
    {
        if (!TryNormalize(value, out string normalized))
        {
            throw new ArgumentException(
                $"AudioContentHash には {EXPECTED_LENGTH} 文字の16進文字列を指定してください。",
                nameof(value));
        }

        Value = normalized;
    }

    /// <summary>
    /// 文字列から AudioContentHash を生成します
    /// </summary>
    /// <param name="value">64文字の16進ハッシュ文字列</param>
    /// <returns>生成された AudioContentHash</returns>
    public static AudioContentHash From(string value) => new(value);

    /// <summary>
    /// 文字列から AudioContentHash の解析を試みます
    /// </summary>
    /// <param name="value">解析対象の文字列</param>
    /// <returns>有効な場合は AudioContentHash、無効または null の場合は null</returns>
    public static AudioContentHash? TryParse(string? value)
    {
        return TryNormalize(value, out string normalized)
            ? new AudioContentHash(normalized)
            : null;
    }

    private static bool TryNormalize(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string trimmed = value.Trim();
        if (trimmed.Length != EXPECTED_LENGTH)
        {
            return false;
        }

        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            bool isHex = (c >= '0' && c <= '9')
                || (c >= 'a' && c <= 'f')
                || (c >= 'A' && c <= 'F');
            if (!isHex)
            {
                return false;
            }
        }

        normalized = trimmed.ToLowerInvariant();
        return true;
    }

    /// <summary>
    /// ハッシュ値の文字列表現を取得します
    /// </summary>
    /// <returns>小文字の SHA-256 16進文字列</returns>
    public override string ToString() => Value ?? string.Empty;
}
