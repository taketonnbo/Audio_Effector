using System;

namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// 楽曲に付与するカスタムタグ名を表す不変値オブジェクト。
/// 前後空白および先頭の半角・全角シャープ（# / ＃）を除去した正規化表記を保持し、
/// 大文字・小文字を区別しない値等価性を保証します。
/// </summary>
public readonly record struct TagName : IEquatable<TagName>, IComparable<TagName>, IComparable
{
    private readonly string? _value;

    /// <summary>
    /// 正規化済みのタグ名文字列（未初期化時は空文字）
    /// </summary>
    public string Value => _value ?? string.Empty;

    /// <summary>
    /// タグ名が未設定（空）かどうか
    /// </summary>
    public bool IsEmpty => string.IsNullOrWhiteSpace(_value);

    /// <summary>
    /// 指定されたタグ文字列を正規化して <see cref="TagName"/> を初期化します
    /// </summary>
    /// <param name="value">タグ文字列（前後空白および先頭 # / ＃ は自動除去）</param>
    /// <exception cref="ArgumentException">正規化後に空文字列となる無効なタグ名が指定された場合</exception>
    public TagName(string value)
    {
        string normalized = Normalize(value);
        if (string.IsNullOrEmpty(normalized))
        {
            throw new ArgumentException("タグ名を空にすることはできません。", nameof(value));
        }

        _value = normalized;
    }

    private TagName(string normalizedValue, bool alreadyNormalized)
    {
        _ = alreadyNormalized;
        _value = normalizedValue;
    }

    /// <summary>
    /// タグ入力文字列から前後空白および先頭の # / ＃ を除去して正規化します
    /// </summary>
    /// <param name="rawTag">未正規化のタグ文字列</param>
    /// <returns>正規化済みタグ名（有効な文字が残らない場合は空文字列）</returns>
    public static string Normalize(string? rawTag)
    {
        if (string.IsNullOrWhiteSpace(rawTag))
        {
            return string.Empty;
        }

        string trimmed = rawTag.Trim();
        trimmed = trimmed.TrimStart('#', '＃').Trim();
        return trimmed;
    }

    /// <summary>
    /// 文字列から <see cref="TagName"/> を生成します
    /// </summary>
    /// <param name="value">タグ文字列</param>
    /// <returns>生成された <see cref="TagName"/></returns>
    public static TagName From(string value) => new(value);

    /// <summary>
    /// 文字列から <see cref="TagName"/> への解析を試みます
    /// </summary>
    /// <param name="rawTag">未正規化のタグ文字列</param>
    /// <param name="tagName">成功時に生成される <see cref="TagName"/>（失敗時は既定値）</param>
    /// <returns>有効なタグ名として解析できた場合は true、それ以外は false</returns>
    public static bool TryParse(string? rawTag, out TagName tagName)
    {
        string normalized = Normalize(rawTag);
        if (string.IsNullOrEmpty(normalized))
        {
            tagName = default;
            return false;
        }

        tagName = new TagName(normalized, true);
        return true;
    }

    /// <summary>
    /// 大文字・小文字を区別せずに他の <see cref="TagName"/> と等価性を判定します
    /// </summary>
    /// <param name="other">比較対象の <see cref="TagName"/></param>
    /// <returns>等価な場合は true</returns>
    public bool Equals(TagName other)
        => string.Equals(Value, other.Value, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 大文字・小文字を区別しないハッシュコードを取得します
    /// </summary>
    /// <returns>ハッシュコード</returns>
    public override int GetHashCode()
        => StringComparer.OrdinalIgnoreCase.GetHashCode(Value);

    /// <summary>
    /// 他の <see cref="TagName"/> と大文字・小文字非区別で順序比較します
    /// </summary>
    /// <param name="other">比較対象の <see cref="TagName"/></param>
    /// <returns>比較結果</returns>
    public int CompareTo(TagName other)
        => StringComparer.OrdinalIgnoreCase.Compare(Value, other.Value);

    /// <inheritdoc />
    public int CompareTo(object? obj)
    {
        if (obj is null)
        {
            return 1;
        }

        if (obj is TagName other)
        {
            return CompareTo(other);
        }

        throw new ArgumentException($"比較対象は {nameof(TagName)} 型である必要があります。", nameof(obj));
    }

    /// <summary>左辺が右辺より小さいかを判定します</summary>
    /// <param name="left">左辺の <see cref="TagName"/></param>
    /// <param name="right">右辺の <see cref="TagName"/></param>
    /// <returns>左辺が右辺より小さい場合は true</returns>
    public static bool operator <(TagName left, TagName right) => left.CompareTo(right) < 0;

    /// <summary>左辺が右辺以下かを判定します</summary>
    /// <param name="left">左辺の <see cref="TagName"/></param>
    /// <param name="right">右辺の <see cref="TagName"/></param>
    /// <returns>左辺が右辺以下の場合は true</returns>
    public static bool operator <=(TagName left, TagName right) => left.CompareTo(right) <= 0;

    /// <summary>左辺が右辺より大きいかを判定します</summary>
    /// <param name="left">左辺の <see cref="TagName"/></param>
    /// <param name="right">右辺の <see cref="TagName"/></param>
    /// <returns>左辺が右辺より大きい場合は true</returns>
    public static bool operator >(TagName left, TagName right) => left.CompareTo(right) > 0;

    /// <summary>左辺が右辺以上かを判定します</summary>
    /// <param name="left">左辺の <see cref="TagName"/></param>
    /// <param name="right">右辺の <see cref="TagName"/></param>
    /// <returns>左辺が右辺以上の場合は true</returns>
    public static bool operator >=(TagName left, TagName right) => left.CompareTo(right) >= 0;

    /// <summary>
    /// 正規化済みタグ名文字列を取得します
    /// </summary>
    /// <returns>タグ名文字列</returns>
    public override string ToString() => Value;
}
