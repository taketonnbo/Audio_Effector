using System.Collections.Generic;
using System.IO;
using AudioEffector.Application.Common;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// データ保存先ディレクトリ移行に関する事前判定ヘルパーを提供します
/// </summary>
public static class DataDirectoryMigrationHelper
{
    /// <summary>
    /// 指定されたディレクトリに管理対象の既存データファイルが 1 件以上存在するかどうかを判定します
    /// </summary>
    /// <param name="sourceDirectory">確認対象のディレクトリパス</param>
    /// <param name="fileSystemService">ファイルシステム操作サービス（省略時は標準実装を使用）</param>
    /// <param name="managedFileNames">判定対象ファイル名一覧（省略時は <see cref="DataDirectoryMigrationService.DefaultManagedFileNames"/> を使用）</param>
    /// <returns>既存データファイルが存在する場合は <see langword="true"/></returns>
    public static bool HasExistingDataFiles(
        string? sourceDirectory,
        IFileSystemService? fileSystemService = null,
        IReadOnlyList<string>? managedFileNames = null)
    {
        if (string.IsNullOrWhiteSpace(sourceDirectory))
        {
            return false;
        }

        IFileSystemService fs = fileSystemService ?? DefaultFileSystemService.Instance;
        if (!fs.DirectoryExists(sourceDirectory))
        {
            return false;
        }

        IReadOnlyList<string> fileNames = managedFileNames ?? DataDirectoryMigrationService.DefaultManagedFileNames;
        foreach (string fileName in fileNames)
        {
            string path = Path.Combine(sourceDirectory, fileName);
            if (fs.FileExists(path))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 2 つのディレクトリパスが正規化後に同一ディレクトリを指すかどうかを判定します
    /// </summary>
    /// <param name="pathA">比較対象のパス 1</param>
    /// <param name="pathB">比較対象のパス 2</param>
    /// <returns>同一ディレクトリであれば <see langword="true"/></returns>
    public static bool IsSameDirectory(string? pathA, string? pathB)
        => DataDirectoryProvider.IsSameDirectory(pathA, pathB);
}
