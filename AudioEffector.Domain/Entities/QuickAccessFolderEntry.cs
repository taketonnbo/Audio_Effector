using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// フォルダ管理画面のクイックアクセスに登録されるフォルダエントリ
/// </summary>
public class QuickAccessFolderEntry
{
    /// <summary>
    /// ユーザーが設定したクイックアクセスの表示名
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 登録対象のフォルダパス
    /// </summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>
    /// 画面表示用の名称（未設定時はフォルダ末尾名へフォールバック）を取得します
    /// </summary>
    public string DisplayName => !string.IsNullOrWhiteSpace(Name)
        ? Name.Trim()
        : FolderPath.GetFallbackName(Path);

    /// <summary>
    /// 現在のインスタンスの複製を生成します
    /// </summary>
    /// <returns>複製された <see cref="QuickAccessFolderEntry"/></returns>
    public QuickAccessFolderEntry Clone() => new()
    {
        Name = Name?.Trim() ?? string.Empty,
        Path = FolderPath.Normalize(Path),
    };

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
