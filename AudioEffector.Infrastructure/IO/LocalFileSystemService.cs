using System;
using System.Collections.Generic;
using System.IO;
using AudioEffector.Application.Common;

namespace AudioEffector.Infrastructure.IO;

/// <summary>
/// <see cref="System.IO"/> を利用したローカルファイルシステム操作の具象実装
/// </summary>
public sealed class LocalFileSystemService : IFileSystemService
{
    /// <summary>
    /// 既定の共有インスタンス
    /// </summary>
    public static LocalFileSystemService Instance { get; } = new();

    /// <inheritdoc />
    public bool DirectoryExists(string? path)
        => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path);

    /// <inheritdoc />
    public bool FileExists(string? path)
        => !string.IsNullOrWhiteSpace(path) && File.Exists(path);

    /// <inheritdoc />
    public IEnumerable<string> EnumerateFiles(
        string path,
        string searchPattern = "*",
        SearchOption searchOption = SearchOption.TopDirectoryOnly)
        => Directory.EnumerateFiles(path, searchPattern, searchOption);

    /// <inheritdoc />
    public IEnumerable<string> EnumerateDirectories(
        string path,
        string searchPattern = "*",
        SearchOption searchOption = SearchOption.TopDirectoryOnly)
        => Directory.EnumerateDirectories(path, searchPattern, searchOption);

    /// <inheritdoc />
    public IEnumerable<string> EnumerateFileSystemEntries(string path)
        => Directory.EnumerateFileSystemEntries(path);

    /// <inheritdoc />
    public string[] GetFiles(string path)
        => Directory.GetFiles(path);

    /// <inheritdoc />
    public string[] GetDirectories(string path)
        => Directory.GetDirectories(path);

    /// <inheritdoc />
    public string? GetParentDirectory(string path)
        => Directory.GetParent(path)?.FullName;

    /// <inheritdoc />
    public void CreateDirectory(string path)
        => Directory.CreateDirectory(path);

    /// <inheritdoc />
    public void DeleteFile(string path)
        => File.Delete(path);

    /// <inheritdoc />
    public void DeleteDirectory(string path, bool recursive = false)
        => Directory.Delete(path, recursive);

    /// <inheritdoc />
    public void CopyFile(string sourceFileName, string destFileName, bool overwrite = false)
        => File.Copy(sourceFileName, destFileName, overwrite);

    /// <inheritdoc />
    public long GetFileLength(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return 0L;
        }

        try
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : 0L;
        }
        catch
        {
            return 0L;
        }
    }

    /// <inheritdoc />
    public (DateTime LastWriteTimeUtc, long? FileSizeBytes) TryGetFileMetadata(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return (DateTime.MinValue, null);
        }

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return (DateTime.MinValue, null);
            }

            return (info.LastWriteTimeUtc, info.Length);
        }
        catch
        {
            return (DateTime.MinValue, null);
        }
    }
}
