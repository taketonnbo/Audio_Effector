using System;

namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// イコライザープリセットを一意に識別する強型付けID
/// </summary>
public readonly record struct EqualizerPresetId : IEquatable<EqualizerPresetId>
{
    /// <summary>
    /// 内部GUID値
    /// </summary>
    public Guid Value { get; }

    /// <summary>
    /// 指定されたGUIDでEqualizerPresetIdを初期化します
    /// </summary>
    /// <param name="value">一意のGUID</param>
    public EqualizerPresetId(Guid value)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("EqualizerPresetIdに空のGUIDを指定することはできません", nameof(value));
        }

        Value = value;
    }

    /// <summary>
    /// 新しいEqualizerPresetIdを生成します
    /// </summary>
    /// <returns>新規生成されたEqualizerPresetId</returns>
    public static EqualizerPresetId New() => new(Guid.NewGuid());

    /// <summary>
    /// GUIDからEqualizerPresetIdを生成します
    /// </summary>
    /// <param name="value">GUID値</param>
    /// <returns>生成されたEqualizerPresetId</returns>
    public static EqualizerPresetId From(Guid value) => new(value);

    /// <summary>
    /// 文字列からEqualizerPresetIdを生成します
    /// </summary>
    /// <param name="value">GUID文字列</param>
    /// <returns>生成されたEqualizerPresetId</returns>
    public static EqualizerPresetId From(string value)
    {
        if (!Guid.TryParse(value, out var guid))
        {
            throw new ArgumentException($"不正なGUID文字列です: {value}", nameof(value));
        }

        return new EqualizerPresetId(guid);
    }

    /// <summary>
    /// 文字列形式に変換します
    /// </summary>
    /// <returns>GUID文字列</returns>
    public override string ToString() => Value.ToString();
}
