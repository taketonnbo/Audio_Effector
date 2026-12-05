using System;
using System.IO;

namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// フォルダパスを表す値オブジェクト。
/// パス正規化・表示用フォルダ名抽出・配下判定などのフォルダパス操作を集約します。
/// </summary>
public readonly record struct FolderPath : IEquatable<FolderPath>, IComparable<FolderPath>, IComparable
{
    private readonly string? _value;

    /// <summary>
    /// 空のフォルダパスを表す既定インスタンス
    /// </summary>
    public static FolderPath Empty => default;

    /// <summary>
    /// 正規化済みのフォルダパス文字列（未設定時は空文字）
    /// </summary>
    public string Value => _value ?? string.Empty;

    /// <summary>
    /// フォルダパスが空かどうか
    /// </summary>
    public bool IsEmpty => string.IsNullOrWhiteSpace(_value);

    /// <summary>
    /// 画面表示用のフォルダ末尾名（取得できない場合は正規化済みパス、空の場合は空文字）
    /// </summary>
    public string FolderName => GetFallbackName(Value);

    private FolderPath(string normalizedValue)
    {
        _value = normalizedValue;
    }

    /// <summary>
    /// 指定されたパス文字列から正規化済みの <see cref="FolderPath"/> を生成します
    /// </summary>
    /// <param name="path">フォルダパス文字列</param>
    /// <returns>生成された <see cref="FolderPath"/></returns>
    /// <exception cref="ArgumentException">パスが null または空白のみの場合</exception>
    public static FolderPath Create(string path)
    {
        string normalized = Normalize(path);
        if (string.IsNullOrEmpty(normalized))
        {
            throw new ArgumentException("フォルダパスを空にすることはできません", nameof(path));
        }

        return new FolderPath(normalized);
    }

    /// <summary>
    /// 指定されたパス文字列から <see cref="FolderPath"/> を生成します（空・空白時は null）
    /// </summary>
    /// <param name="path">フォルダパス文字列</param>
    /// <returns>生成された <see cref="FolderPath"/>、無効な場合は null</returns>
    public static FolderPath? TryCreate(string? path)
    {
        string normalized = Normalize(path);
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        return new FolderPath(normalized);
    }

    /// <summary>
    /// null や空白を許容して <see cref="FolderPath"/> を生成します（空・空白時は <see cref="Empty"/>）
    /// </summary>
    /// <param name="path">フォルダパス文字列</param>
    /// <returns>生成された <see cref="FolderPath"/></returns>
    public static FolderPath FromNullable(string? path)
    {
        string normalized = Normalize(path);
        return string.IsNullOrEmpty(normalized) ? Empty : new FolderPath(normalized);
    }

    /// <summary>
    /// フォルダパスを前後空白除去および末尾区切り文字（ルート除く）除去で正規化します
    /// </summary>
    /// <param name="folderPath">正規化対象のフォルダパス</param>
    /// <returns>正規化済みのフォルダパス（空白のみの場合は空文字）</returns>
    public static string Normalize(string? folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return string.Empty;
        }

        string trimmed = folderPath.Trim();

        // ドライブ指定子のみ（例: "C:"）の場合はルート表記へ正規化する
        if (trimmed.Length == 2 && trimmed[1] == ':')
        {
            return trimmed + Path.DirectorySeparatorChar;
        }

        string? root = TryGetPathRoot(trimmed);
        if (!string.IsNullOrEmpty(root) && string.Equals(trimmed, root, StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        string stripped = trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.IsNullOrEmpty(stripped))
        {
            return trimmed;
        }

        // ドライブ指定子のみ（例: "C:"）になった場合はルート表記へ戻す
        if (stripped.Length == 2 && stripped[1] == ':')
        {
            return stripped + Path.DirectorySeparatorChar;
        }

        return stripped;
    }

    /// <summary>
    /// フォルダパスから既定の表示名（フォルダ末尾名）を抽出します
    /// </summary>
    /// <param name="folderPath">対象のフォルダパス</param>
    /// <returns>抽出されたフォルダ名（取得できない場合は正規化済みパス）</returns>
    public static string GetFallbackName(string? folderPath)
    {
        string normalized = Normalize(folderPath);
        if (string.IsNullOrEmpty(normalized))
        {
            return string.Empty;
        }

        string fileName = Path.GetFileName(normalized);
        return string.IsNullOrWhiteSpace(fileName) ? normalized : fileName;
    }

    /// <summary>
    /// グルーピング・辞書キー用の小文字正規化パス文字列を返します
    /// </summary>
    /// <returns>末尾区切り文字を除去して小文字化したパス文字列（空時は空文字）</returns>
    public string ToNormalizedKey()
    {
        if (IsEmpty)
        {
            return string.Empty;
        }

        return Value.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
    }

    /// <summary>
    /// 指定された音声ファイルパスがこのフォルダの配下に属するかどうかを判定します（兄弟プレフィックス誤一致を防止）
    /// </summary>
    /// <param name="audioPath">判定対象の音声ファイルパス</param>
    /// <returns>配下に属する場合は true、それ以外は false</returns>
    public bool Contains(AudioPath audioPath)
    {
        return !audioPath.IsEmpty && ContainsPath(audioPath.Value);
    }

    /// <summary>
    /// 指定されたファイルパス文字列がこのフォルダの配下に属するかどうかを判定します（兄弟プレフィックス誤一致を防止）
    /// </summary>
    /// <param name="filePath">判定対象のファイルパス文字列</param>
    /// <returns>配下に属する場合は true、それ以外は false</returns>
    public bool ContainsPath(string? filePath)
    {
        if (IsEmpty || string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            string fullFile = Path.GetFullPath(filePath);
            string fullRoot = Path.GetFullPath(Value)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            return fullFile.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 他の <see cref="FolderPath"/> と序数比較します
    /// </summary>
    /// <param name="other">比較対象の <see cref="FolderPath"/></param>
    /// <returns>比較結果</returns>
    public int CompareTo(FolderPath other) => string.Compare(Value, other.Value, StringComparison.Ordinal);

    /// <inheritdoc />
    public int CompareTo(object? obj)
    {
        if (obj is null)
        {
            return 1;
        }

        if (obj is FolderPath other)
        {
            return CompareTo(other);
        }

        throw new ArgumentException($"比較対象は {nameof(FolderPath)} 型である必要があります。", nameof(obj));
    }

    /// <summary>左辺が右辺より小さいかを判定します</summary>
    /// <param name="left">左辺の <see cref="FolderPath"/></param>
    /// <param name="right">右辺の <see cref="FolderPath"/></param>
    /// <returns>左辺が右辺より小さい場合は true</returns>
    public static bool operator <(FolderPath left, FolderPath right) => left.CompareTo(right) < 0;

    /// <summary>左辺が右辺以下かを判定します</summary>
    /// <param name="left">左辺の <see cref="FolderPath"/></param>
    /// <param name="right">右辺の <see cref="FolderPath"/></param>
    /// <returns>左辺が右辺以下の場合は true</returns>
    public static bool operator <=(FolderPath left, FolderPath right) => left.CompareTo(right) <= 0;

    /// <summary>左辺が右辺より大きいかを判定します</summary>
    /// <param name="left">左辺の <see cref="FolderPath"/></param>
    /// <param name="right">右辺の <see cref="FolderPath"/></param>
    /// <returns>左辺が右辺より大きい場合は true</returns>
    public static bool operator >(FolderPath left, FolderPath right) => left.CompareTo(right) > 0;

    /// <summary>左辺が右辺以上かを判定します</summary>
    /// <param name="left">左辺の <see cref="FolderPath"/></param>
    /// <param name="right">右辺の <see cref="FolderPath"/></param>
    /// <returns>左辺が右辺以上の場合は true</returns>
    public static bool operator >=(FolderPath left, FolderPath right) => left.CompareTo(right) >= 0;

    /// <summary>
    /// 文字列形式（正規化済みフォルダパス）に変換します
    /// </summary>
    /// <returns>フォルダパス文字列</returns>
    public override string ToString() => Value;

    private static string? TryGetPathRoot(string path)
    {
        try
        {
            return Path.GetPathRoot(path);
        }
        catch
        {
            return null;
        }
    }
}
