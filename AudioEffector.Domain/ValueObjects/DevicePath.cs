using System;
using System.ComponentModel;
using System.Globalization;

namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// ポータブルデバイス（USB / MTP）上のフォルダまたはファイルパスを表す値オブジェクト。
/// 大文字・小文字を区別しない等価性およびハッシュ計算を提供します。
/// </summary>
[TypeConverter(typeof(DevicePathTypeConverter))]
public readonly record struct DevicePath : IEquatable<DevicePath>, IComparable<DevicePath>, IComparable
{
    private readonly string? _value;

    /// <summary>
    /// 空のデバイスパスを表す既定インスタンス
    /// </summary>
    public static DevicePath Empty => default;

    /// <summary>
    /// デバイス上のパス文字列（未設定時は空文字）
    /// </summary>
    public string Value => _value ?? string.Empty;

    /// <summary>
    /// パスが未設定（空）かどうか
    /// </summary>
    public bool IsEmpty => string.IsNullOrWhiteSpace(_value);

    /// <summary>
    /// パス末尾のファイル名またはフォルダ名（未設定時は空文字）
    /// </summary>
    public string FileName => IsEmpty ? string.Empty : AudioPath.FromNullable(Value).FileName;

    private DevicePath(string value)
    {
        _value = value;
    }

    /// <summary>
    /// 指定されたパス文字列から <see cref="DevicePath"/> を生成します
    /// </summary>
    /// <param name="path">デバイス上のパス文字列</param>
    /// <returns>生成された <see cref="DevicePath"/></returns>
    /// <exception cref="ArgumentException">パスが null または空白のみの場合</exception>
    public static DevicePath Create(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("デバイスパスを空にすることはできません", nameof(path));
        }

        return new DevicePath(path.Trim());
    }

    /// <summary>
    /// 指定されたパス文字列から <see cref="DevicePath"/> を生成します（空・空白時は null）
    /// </summary>
    /// <param name="path">デバイス上のパス文字列</param>
    /// <returns>生成された <see cref="DevicePath"/>、無効な場合は null</returns>
    public static DevicePath? TryCreate(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        return new DevicePath(path.Trim());
    }

    /// <summary>
    /// null や空白を許容して <see cref="DevicePath"/> を生成します（空・空白時は <see cref="Empty"/>）
    /// </summary>
    /// <param name="path">デバイス上のパス文字列</param>
    /// <returns>生成された <see cref="DevicePath"/></returns>
    public static DevicePath FromNullable(string? path)
    {
        return string.IsNullOrWhiteSpace(path) ? Empty : new DevicePath(path.Trim());
    }

    /// <summary>
    /// 他の <see cref="DevicePath"/> と大文字・小文字を区別せず等価判定します
    /// </summary>
    /// <param name="other">比較対象の <see cref="DevicePath"/></param>
    /// <returns>等価な場合は true、それ以外は false</returns>
    public bool Equals(DevicePath other)
    {
        return string.Equals(Value, other.Value, StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return StringComparer.OrdinalIgnoreCase.GetHashCode(Value);
    }

    /// <summary>
    /// 他の <see cref="DevicePath"/> と大文字・小文字非区別で比較します
    /// </summary>
    /// <param name="other">比較対象の <see cref="DevicePath"/></param>
    /// <returns>比較結果</returns>
    public int CompareTo(DevicePath other)
    {
        return string.Compare(Value, other.Value, StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public int CompareTo(object? obj)
    {
        if (obj is null)
        {
            return 1;
        }

        if (obj is DevicePath other)
        {
            return CompareTo(other);
        }

        throw new ArgumentException($"比較対象は {nameof(DevicePath)} 型である必要があります。", nameof(obj));
    }

    /// <summary>左辺が右辺より小さいかを判定します</summary>
    /// <param name="left">左辺の <see cref="DevicePath"/></param>
    /// <param name="right">右辺の <see cref="DevicePath"/></param>
    /// <returns>左辺が右辺より小さい場合は true</returns>
    public static bool operator <(DevicePath left, DevicePath right) => left.CompareTo(right) < 0;

    /// <summary>左辺が右辺以下かを判定します</summary>
    /// <param name="left">左辺の <see cref="DevicePath"/></param>
    /// <param name="right">右辺の <see cref="DevicePath"/></param>
    /// <returns>左辺が右辺以下の場合は true</returns>
    public static bool operator <=(DevicePath left, DevicePath right) => left.CompareTo(right) <= 0;

    /// <summary>左辺が右辺より大きいかを判定します</summary>
    /// <param name="left">左辺の <see cref="DevicePath"/></param>
    /// <param name="right">右辺の <see cref="DevicePath"/></param>
    /// <returns>左辺が右辺より大きい場合は true</returns>
    public static bool operator >(DevicePath left, DevicePath right) => left.CompareTo(right) > 0;

    /// <summary>左辺が右辺以上かを判定します</summary>
    /// <param name="left">左辺の <see cref="DevicePath"/></param>
    /// <param name="right">右辺の <see cref="DevicePath"/></param>
    /// <returns>左辺が右辺以上の場合は true</returns>
    public static bool operator >=(DevicePath left, DevicePath right) => left.CompareTo(right) >= 0;

    /// <summary>
    /// 文字列形式（デバイスパス）に変換します
    /// </summary>
    /// <returns>デバイスパス文字列</returns>
    public override string ToString() => Value;

    /// <summary>
    /// string 型から <see cref="DevicePath"/> への暗黙的型変換
    /// </summary>
    /// <param name="path">デバイスパス文字列</param>
    /// <returns>変換後の <see cref="DevicePath"/></returns>
    public static implicit operator DevicePath(string? path) => FromNullable(path);

    /// <summary>
    /// <see cref="DevicePath"/> から string 型への暗黙的型変換
    /// </summary>
    /// <param name="path"><see cref="DevicePath"/> インスタンス</param>
    /// <returns>内部パス文字列</returns>
    public static implicit operator string(DevicePath path) => path.Value;
}

/// <summary>
/// <see cref="DevicePath"/> と <see cref="string"/> の相互変換を提供する TypeConverter（WPF バインディング互換用）
/// </summary>
public sealed class DevicePathTypeConverter : TypeConverter
{
    /// <inheritdoc />
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType)
        => sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    /// <inheritdoc />
    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value)
        => value is string s ? DevicePath.FromNullable(s) : base.ConvertFrom(context, culture, value);

    /// <inheritdoc />
    public override bool CanConvertTo(ITypeDescriptorContext? context, Type? destinationType)
        => destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    /// <inheritdoc />
    public override object? ConvertTo(ITypeDescriptorContext? context, CultureInfo? culture, object? value, Type destinationType)
    {
        if (destinationType == typeof(string) && value is DevicePath devicePath)
        {
            return devicePath.Value;
        }

        return base.ConvertTo(context, culture, value, destinationType);
    }
}
