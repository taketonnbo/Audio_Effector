namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// フォルダ管理画面のクイックアクセスに登録されるフォルダエントリを表す不変の値オブジェクト
/// </summary>
public sealed record QuickAccessFolderEntry
{
    private readonly string _name = string.Empty;
    private readonly FolderPath _path = FolderPath.Empty;

    /// <summary>
    /// ユーザーが設定したクイックアクセスの表示名
    /// </summary>
    public string Name
    {
        get => _name;
        init => _name = value?.Trim() ?? string.Empty;
    }

    /// <summary>
    /// 登録対象のフォルダパス
    /// </summary>
    public FolderPath Path
    {
        get => _path;
        init => _path = value;
    }

    /// <summary>
    /// 空の <see cref="QuickAccessFolderEntry"/> を初期化します
    /// </summary>
    public QuickAccessFolderEntry()
    {
    }

    /// <summary>
    /// 表示名とフォルダパスを指定して <see cref="QuickAccessFolderEntry"/> を初期化します
    /// </summary>
    /// <param name="name">クイックアクセスの表示名</param>
    /// <param name="path">登録対象のフォルダパス</param>
    public QuickAccessFolderEntry(string name, FolderPath path)
    {
        Name = name;
        Path = path;
    }

    /// <summary>
    /// フォルダパスを前後空白除去および末尾区切り文字（ルート除く）除去で正規化します
    /// </summary>
    /// <param name="folderPath">正規化対象のフォルダパス</param>
    /// <returns>正規化済みのフォルダパス（空白のみの場合は空文字）</returns>
    public static string NormalizeFolderPath(string? folderPath) => FolderPath.Normalize(folderPath);

    /// <summary>
    /// フォルダパスから既定の表示名（フォルダ末尾名）を抽出します
    /// </summary>
    /// <param name="folderPath">対象のフォルダパス</param>
    /// <returns>抽出されたフォルダ名（取得できない場合は正規化済みパス）</returns>
    public static string GetFallbackFolderName(string? folderPath) => FolderPath.GetFallbackName(folderPath);
}
