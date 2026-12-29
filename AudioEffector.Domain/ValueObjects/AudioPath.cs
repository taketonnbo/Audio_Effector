using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;

namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// 音声ファイルのパスを表す値オブジェクト
/// </summary>
[TypeConverter(typeof(AudioPathTypeConverter))]
public readonly record struct AudioPath : IEquatable<AudioPath>, IComparable<AudioPath>, IComparable
{
    private static readonly HashSet<string> SupportedExtensionSet = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".aiff", ".aif", ".wma", ".m4a", ".mp4", ".flac", ".aac", ".ogg", ".opus", ".alac", ".dsf", ".dff"
    };

    private static readonly HashSet<string> LosslessExtensionSet = new(StringComparer.OrdinalIgnoreCase)
    {
        ".flac", ".wav", ".aiff", ".aif", ".alac", ".dsf", ".dff"
    };

    private readonly string? _value;
    private readonly string? _extension;
    private readonly string? _fileName;

    /// <summary>
    /// 空のファイルパスを表す既定インスタンス
    /// </summary>
    public static AudioPath Empty => default;

    /// <summary>
    /// サポート対象の音声ファイル拡張子一覧（大文字・小文字を区別しない単一ソース）
    /// </summary>
    public static IReadOnlySet<string> SupportedExtensions => SupportedExtensionSet;

    /// <summary>
    /// 拡張子のみで可逆圧縮・非圧縮と判定できるロスレス拡張子一覧（大文字・小文字を区別しない単一ソース）
    /// </summary>
    public static IReadOnlySet<string> LosslessExtensions => LosslessExtensionSet;

    /// <summary>
    /// ファイルパスの文字列（未設定時は空文字）
    /// </summary>
    public string Value => _value ?? string.Empty;

    /// <summary>
    /// ファイル拡張子（小文字、例: ".mp3"。未設定時は空文字）
    /// </summary>
    public string Extension => _extension ?? string.Empty;

    /// <summary>
    /// ファイル名（拡張子含む。未設定時は空文字）
    /// </summary>
    public string FileName => _fileName ?? string.Empty;

    /// <summary>
    /// 拡張子を除いたファイル名（未設定時は空文字）
    /// </summary>
    public string FileNameWithoutExtension => IsEmpty ? string.Empty : Path.GetFileNameWithoutExtension(Value);

    /// <summary>
    /// パスが未設定（空）かどうか
    /// </summary>
    public bool IsEmpty => string.IsNullOrWhiteSpace(_value);

    private AudioPath(string value, string extension, string fileName)
    {
        _value = value;
        _extension = extension;
        _fileName = fileName;
    }

    /// <summary>
    /// 指定されたパスからAudioPathを生成します
    /// </summary>
    /// <param name="path">ファイルパス文字列</param>
    /// <returns>生成されたAudioPath</returns>
    public static AudioPath Create(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("ファイルパスを空にすることはできません", nameof(path));
        }

        var trimmed = path.Trim();
        var extension = Path.GetExtension(trimmed).ToLowerInvariant();
        var fileName = Path.GetFileName(trimmed);

        return new AudioPath(trimmed, extension, fileName);
    }

    /// <summary>
    /// 指定されたパス文字列から <see cref="AudioPath"/> を生成します（空・空白時は null）
    /// </summary>
    /// <param name="path">ファイルパス文字列</param>
    /// <returns>生成された <see cref="AudioPath"/>、無効な場合は null</returns>
    public static AudioPath? TryCreate(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        return Create(path);
    }

    /// <summary>
    /// null や空白を許容して <see cref="AudioPath"/> を生成します（空・空白時は <see cref="Empty"/>）
    /// </summary>
    /// <param name="path">ファイルパス文字列</param>
    /// <returns>生成された <see cref="AudioPath"/></returns>
    public static AudioPath FromNullable(string? path)
    {
        return string.IsNullOrWhiteSpace(path) ? Empty : Create(path);
    }

    /// <summary>
    /// 親ディレクトリを表す <see cref="FolderPath"/> を取得します（取得できない場合は null）
    /// </summary>
    /// <returns>親ディレクトリの <see cref="FolderPath"/>、または null</returns>
    public FolderPath? GetDirectory()
    {
        if (IsEmpty)
        {
            return null;
        }

        try
        {
            string? dir = Path.GetDirectoryName(Value);
            return FolderPath.TryCreate(dir);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 親ディレクトリの正規化済みパス文字列を取得します（取得できない場合は空文字）
    /// </summary>
    /// <returns>親ディレクトリパス文字列</returns>
    public string GetDirectoryPath() => GetDirectory()?.Value ?? string.Empty;

    /// <summary>
    /// 指定されたフォルダの配下に属するかどうかを判定します
    /// </summary>
    /// <param name="folder">ルートフォルダパス</param>
    /// <returns>配下に属する場合は true、それ以外は false</returns>
    public bool IsUnderFolder(FolderPath folder) => folder.Contains(this);

    /// <summary>
    /// 指定されたファイルパスまたは拡張子文字列がサポート対象の音声フォーマットかどうかを判定します
    /// </summary>
    /// <param name="pathOrExtension">ファイルパスまたは拡張子（例: ".flac", "song.dsf"）</param>
    /// <returns>サポート対象の場合は true、それ以外は false</returns>
    public static bool IsSupportedAudioExtension(string? pathOrExtension)
    {
        string ext = NormalizeExtension(pathOrExtension);
        return !string.IsNullOrEmpty(ext) && SupportedExtensionSet.Contains(ext);
    }

    /// <summary>
    /// 指定されたファイルパスまたは拡張子文字列が拡張子ベースでロスレス対象かどうかを判定します
    /// </summary>
    /// <param name="pathOrExtension">ファイルパスまたは拡張子（例: ".flac", "song.aif"）</param>
    /// <returns>拡張子ベースでロスレスの場合は true、それ以外は false</returns>
    public static bool IsLosslessExtension(string? pathOrExtension)
    {
        string ext = NormalizeExtension(pathOrExtension);
        return !string.IsNullOrEmpty(ext) && LosslessExtensionSet.Contains(ext);
    }

    /// <summary>
    /// サポート対象の音声フォーマットかどうかを判定します
    /// </summary>
    /// <returns>サポート対象の場合はtrue、それ以外はfalse</returns>
    public bool IsSupportedAudioFormat()
    {
        return !string.IsNullOrEmpty(Extension) && SupportedExtensionSet.Contains(Extension);
    }

    /// <summary>
    /// 他の <see cref="AudioPath"/> と序数比較します
    /// </summary>
    /// <param name="other">比較対象の <see cref="AudioPath"/></param>
    /// <returns>比較結果</returns>
    public int CompareTo(AudioPath other) => string.Compare(Value, other.Value, StringComparison.Ordinal);

    /// <inheritdoc />
    public int CompareTo(object? obj)
    {
        if (obj is null)
        {
            return 1;
        }

        if (obj is AudioPath other)
        {
            return CompareTo(other);
        }

        throw new ArgumentException($"比較対象は {nameof(AudioPath)} 型である必要があります。", nameof(obj));
    }

    /// <summary>左辺が右辺より小さいかを判定します</summary>
    /// <param name="left">左辺の <see cref="AudioPath"/></param>
    /// <param name="right">右辺の <see cref="AudioPath"/></param>
    /// <returns>左辺が右辺より小さい場合は true</returns>
    public static bool operator <(AudioPath left, AudioPath right) => left.CompareTo(right) < 0;

    /// <summary>左辺が右辺以下かを判定します</summary>
    /// <param name="left">左辺の <see cref="AudioPath"/></param>
    /// <param name="right">右辺の <see cref="AudioPath"/></param>
    /// <returns>左辺が右辺以下の場合は true</returns>
    public static bool operator <=(AudioPath left, AudioPath right) => left.CompareTo(right) <= 0;

    /// <summary>左辺が右辺より大きいかを判定します</summary>
    /// <param name="left">左辺の <see cref="AudioPath"/></param>
    /// <param name="right">右辺の <see cref="AudioPath"/></param>
    /// <returns>左辺が右辺より大きい場合は true</returns>
    public static bool operator >(AudioPath left, AudioPath right) => left.CompareTo(right) > 0;

    /// <summary>左辺が右辺以上かを判定します</summary>
    /// <param name="left">左辺の <see cref="AudioPath"/></param>
    /// <param name="right">右辺の <see cref="AudioPath"/></param>
    /// <returns>左辺が右辺以上の場合は true</returns>
    public static bool operator >=(AudioPath left, AudioPath right) => left.CompareTo(right) >= 0;

    /// <summary>
    /// 文字列形式（フルパス）に変換します
    /// </summary>
    /// <returns>フルパス文字列</returns>
    public override string ToString() => Value;

    /// <summary>
    /// string型からAudioPathへの暗黙的型変換
    /// </summary>
    /// <param name="path">パス文字列</param>
    /// <returns>変換後のAudioPath</returns>
    public static implicit operator AudioPath(string? path) => FromNullable(path);

    /// <summary>
    /// AudioPathからstring型への暗黙的型変換
    /// </summary>
    /// <param name="path">AudioPathインスタンス</param>
    /// <returns>内部パス文字列</returns>
    public static implicit operator string(AudioPath path) => path.Value;

    /// <summary>
    /// ファイルパスまたは拡張子文字列から小文字正規化された拡張子を抽出します
    /// </summary>
    /// <param name="pathOrExtension">ファイルパスまたは拡張子</param>
    /// <returns>小文字正規化された拡張子（取得できない場合は空文字）</returns>
    internal static string NormalizeExtension(string? pathOrExtension)
    {
        if (string.IsNullOrWhiteSpace(pathOrExtension))
        {
            return string.Empty;
        }

        string trimmed = pathOrExtension.Trim();
        if (trimmed.StartsWith('.') && trimmed.IndexOfAny(['\\', '/', ':']) < 0 && trimmed.LastIndexOf('.') == 0)
        {
            return trimmed.ToLowerInvariant();
        }

        return Path.GetExtension(trimmed).ToLowerInvariant();
    }
}

/// <summary>
/// <see cref="AudioPath"/> と <see cref="string"/> の相互変換を提供する TypeConverter（WPF バインディング互換用）
/// </summary>
public sealed class AudioPathTypeConverter : TypeConverter
{
    /// <inheritdoc />
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType)
        => sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    /// <inheritdoc />
    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value)
        => value is string s ? AudioPath.FromNullable(s) : base.ConvertFrom(context, culture, value);

    /// <inheritdoc />
    public override bool CanConvertTo(ITypeDescriptorContext? context, Type? destinationType)
        => destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    /// <inheritdoc />
    public override object? ConvertTo(ITypeDescriptorContext? context, CultureInfo? culture, object? value, Type destinationType)
    {
        if (destinationType == typeof(string) && value is AudioPath audioPath)
        {
            return audioPath.Value;
        }

        return base.ConvertTo(context, culture, value, destinationType);
    }
}
