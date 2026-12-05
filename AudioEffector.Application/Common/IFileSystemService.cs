using System;
using System.Collections.Generic;
using System.IO;

namespace AudioEffector.Application.Common;

/// <summary>
/// ローカルファイルシステムへの操作を抽象化するポートインターフェース
/// </summary>
public interface IFileSystemService
{
    /// <summary>
    /// 指定されたディレクトリが存在するかどうかを判定します
    /// </summary>
    /// <param name="path">ディレクトリパス</param>
    /// <returns>存在する場合は <see langword="true"/></returns>
    bool DirectoryExists(string? path);

    /// <summary>
    /// 指定されたファイルが存在するかどうかを判定します
    /// </summary>
    /// <param name="path">ファイルパス</param>
    /// <returns>存在する場合は <see langword="true"/></returns>
    bool FileExists(string? path);

    /// <summary>
    /// 指定されたディレクトリ配下のファイルを列挙します
    /// </summary>
    /// <param name="path">対象ディレクトリパス</param>
    /// <param name="searchPattern">検索パターン（既定: "*"）</param>
    /// <param name="searchOption">検索オプション（既定: TopDirectoryOnly）</param>
    /// <returns>ファイルパスの列挙</returns>
    IEnumerable<string> EnumerateFiles(
        string path,
        string searchPattern = "*",
        SearchOption searchOption = SearchOption.TopDirectoryOnly);

    /// <summary>
    /// 指定されたディレクトリ配下のサブディレクトリを列挙します
    /// </summary>
    /// <param name="path">対象ディレクトリパス</param>
    /// <param name="searchPattern">検索パターン（既定: "*"）</param>
    /// <param name="searchOption">検索オプション（既定: TopDirectoryOnly）</param>
    /// <returns>ディレクトリパスの列挙</returns>
    IEnumerable<string> EnumerateDirectories(
        string path,
        string searchPattern = "*",
        SearchOption searchOption = SearchOption.TopDirectoryOnly);

    /// <summary>
    /// 指定されたディレクトリ配下のファイルおよびディレクトリを列挙します
    /// </summary>
    /// <param name="path">対象ディレクトリパス</param>
    /// <returns>エントリパスの列挙</returns>
    IEnumerable<string> EnumerateFileSystemEntries(string path);

    /// <summary>
    /// 指定されたディレクトリ直下のファイル一覧を取得します
    /// </summary>
    /// <param name="path">対象ディレクトリパス</param>
    /// <returns>ファイルパス配列</returns>
    string[] GetFiles(string path);

    /// <summary>
    /// 指定されたディレクトリ直下のサブディレクトリ一覧を取得します
    /// </summary>
    /// <param name="path">対象ディレクトリパス</param>
    /// <returns>ディレクトリパス配列</returns>
    string[] GetDirectories(string path);

    /// <summary>
    /// 指定されたパスの親ディレクトリパスを取得します
    /// </summary>
    /// <param name="path">対象パス</param>
    /// <returns>親ディレクトリパス（ルート等の場合は <see langword="null"/>）</returns>
    string? GetParentDirectory(string path);

    /// <summary>
    /// 指定されたディレクトリを作成します（既存の場合は何もしません）
    /// </summary>
    /// <param name="path">作成するディレクトリパス</param>
    void CreateDirectory(string path);

    /// <summary>
    /// 指定されたファイルを削除します
    /// </summary>
    /// <param name="path">削除するファイルパス</param>
    void DeleteFile(string path);

    /// <summary>
    /// 指定されたディレクトリを削除します
    /// </summary>
    /// <param name="path">削除するディレクトリパス</param>
    /// <param name="recursive">配下のファイル・サブディレクトリも再帰削除する場合は <see langword="true"/></param>
    void DeleteDirectory(string path, bool recursive = false);

    /// <summary>
    /// ファイルをコピーします
    /// </summary>
    /// <param name="sourceFileName">コピー元ファイルパス</param>
    /// <param name="destFileName">コピー先ファイルパス</param>
    /// <param name="overwrite">既存ファイルを上書きする場合は <see langword="true"/></param>
    void CopyFile(string sourceFileName, string destFileName, bool overwrite = false);

    /// <summary>
    /// 指定されたファイルのサイズ（バイト単位）を取得します（存在しない場合は 0）
    /// </summary>
    /// <param name="path">ファイルパス</param>
    /// <returns>ファイルサイズ（バイト）</returns>
    long GetFileLength(string? path);

    /// <summary>
    /// 指定されたファイルの最終更新日時（UTC）およびファイルサイズ（バイト）を安全に取得します
    /// </summary>
    /// <param name="path">ファイルパス</param>
    /// <returns>取得した最終更新日時（UTC、失敗時は <see cref="DateTime.MinValue"/>）とサイズ（失敗時は <see langword="null"/>）</returns>
    (DateTime LastWriteTimeUtc, long? FileSizeBytes) TryGetFileMetadata(string path);
}
