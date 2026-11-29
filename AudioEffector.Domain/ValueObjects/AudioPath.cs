using System;
using System.Collections.Generic;
using System.IO;

namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// 音声ファイルのパスを表す値オブジェクト
/// </summary>
public readonly record struct AudioPath : IEquatable<AudioPath>
{
    private static readonly HashSet<string> SupportedExtensionSet = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".aiff", ".aif", ".wma", ".m4a", ".mp4", ".flac", ".aac", ".ogg", ".opus", ".alac", ".dsf", ".dff"
    };

    private static readonly HashSet<string> LosslessExtensionSet = new(StringComparer.OrdinalIgnoreCase)
    {
        ".flac", ".wav", ".aiff", ".aif", ".alac", ".dsf", ".dff"
    };

    /// <summary>
    /// サポート対象の音声ファイル拡張子一覧（大文字・小文字を区別しない単一ソース）
    /// </summary>
    public static IReadOnlySet<string> SupportedExtensions => SupportedExtensionSet;

    /// <summary>
    /// 拡張子のみで可逆圧縮・非圧縮と判定できるロスレス拡張子一覧（大文字・小文字を区別しない単一ソース）
    /// </summary>
    public static IReadOnlySet<string> LosslessExtensions => LosslessExtensionSet;

    /// <summary>
    /// ファイルパスの文字列
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// ファイル拡張子（小文字、例: ".mp3"）
    /// </summary>
    public string Extension { get; }

    /// <summary>
    /// ファイル名（拡張子含む）
    /// </summary>
    public string FileName { get; }

    private AudioPath(string value, string extension, string fileName)
    {
        Value = value;
        Extension = extension;
        FileName = fileName;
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
    /// 文字列形式（フルパス）に変換します
    /// </summary>
    /// <returns>フルパス文字列</returns>
    public override string ToString() => Value;

    /// <summary>
    /// string型からAudioPathへの暗黙的型変換
    /// </summary>
    /// <param name="path">パス文字列</param>
    /// <returns>変換後のAudioPath</returns>
    public static implicit operator AudioPath(string path) => string.IsNullOrWhiteSpace(path) ? default : Create(path);

    /// <summary>
    /// AudioPathからstring型への暗黙的型変換
    /// </summary>
    /// <param name="path">AudioPathインスタンス</param>
    /// <returns>内部パス文字列</returns>
    public static implicit operator string(AudioPath path) => path.Value ?? string.Empty;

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
