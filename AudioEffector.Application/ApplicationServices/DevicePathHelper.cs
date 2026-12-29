using System;
using System.IO;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities.DataTransfer;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 機器転送・逆同期におけるパス解決、ルート境界判定、既定フォルダ解決、および保存ファイル名正規化を担当する純粋ヘルパー
/// </summary>
public static class DevicePathHelper
{
    /// <summary>
    /// 現在表示中のデバイスパスに対する親ディレクトリパスを解決します
    /// </summary>
    /// <param name="kind">デバイス接続方式</param>
    /// <param name="currentPath">現在表示中のパス</param>
    /// <param name="fileSystemService">ローカルファイルシステム操作サービス（省略時は既定実装を使用）</param>
    /// <returns>親ディレクトリパス（これ以上遡れない場合は <see langword="null"/>）</returns>
    public static string? GetParentDirectoryPath(
        ConnectedDeviceKind kind,
        string currentPath,
        IFileSystemService? fileSystemService = null)
    {
        if (string.IsNullOrEmpty(currentPath))
        {
            return null;
        }

        if (kind == ConnectedDeviceKind.FileSystem)
        {
            return (fileSystemService ?? DefaultFileSystemService.Instance).GetParentDirectory(currentPath);
        }

        if (currentPath == @"\" || currentPath == "/")
        {
            return null;
        }

        string? parentPath = Path.GetDirectoryName(currentPath);
        return string.IsNullOrEmpty(parentPath) ? @"\" : parentPath;
    }

    /// <summary>
    /// 指定パスがデバイスのルートディレクトリ直下であるかを判定します
    /// </summary>
    /// <param name="kind">デバイス接続方式</param>
    /// <param name="rootPath">デバイスのルートパス</param>
    /// <param name="path">判定対象パス</param>
    /// <returns>ルートディレクトリ直下の場合は <see langword="true"/></returns>
    public static bool IsDeviceRootPath(ConnectedDeviceKind kind, string? rootPath, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        string normalizedPath = path.Trim().TrimEnd('\\', '/');
        if (kind == ConnectedDeviceKind.Mtp)
        {
            return string.IsNullOrEmpty(normalizedPath);
        }

        string normalizedRoot = (rootPath ?? string.Empty).Trim().TrimEnd('\\', '/');
        return string.Equals(normalizedPath, normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 指定された転送先パスがデバイスのルートパス配下（または一致）であるかをディレクトリ境界を考慮して判定します
    /// </summary>
    /// <param name="destinationFolder">検証対象の転送先フォルダパス</param>
    /// <param name="rootPath">デバイスのルートパス</param>
    /// <returns>ルートパス配下または一致する場合は <see langword="true"/></returns>
    public static bool IsDestinationWithinRootPath(string destinationFolder, string? rootPath)
    {
        if (string.IsNullOrWhiteSpace(destinationFolder) || string.IsNullOrWhiteSpace(rootPath))
        {
            return false;
        }

        string normalizedDestination = Path.TrimEndingDirectorySeparator(destinationFolder.Trim());
        string normalizedRoot = Path.TrimEndingDirectorySeparator(rootPath.Trim());
        if (string.Equals(normalizedDestination, normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (normalizedRoot.EndsWith(Path.DirectorySeparatorChar) || normalizedRoot.EndsWith(Path.AltDirectorySeparatorChar))
        {
            return normalizedDestination.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
        }

        return normalizedDestination.Length > normalizedRoot.Length
            && normalizedDestination.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)
            && (normalizedDestination[normalizedRoot.Length] == Path.DirectorySeparatorChar
                || normalizedDestination[normalizedRoot.Length] == Path.AltDirectorySeparatorChar);
    }

    /// <summary>
    /// 指定された対象パスが基準ディレクトリ自体またはそのサブディレクトリ配下に属するかどうかを判定します
    /// </summary>
    /// <param name="targetPath">判定対象のパス</param>
    /// <param name="baseDirectory">基準ディレクトリパス</param>
    /// <returns>配下（または同一ディレクトリ）である場合は <see langword="true"/></returns>
    public static bool IsPathWithinDirectory(string? targetPath, string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(targetPath) || string.IsNullOrWhiteSpace(baseDirectory))
        {
            return false;
        }

        try
        {
            string fullTarget = Path.GetFullPath(targetPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string fullBase = Path.GetFullPath(baseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            if (string.Equals(fullTarget, fullBase, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string prefix = fullBase + Path.DirectorySeparatorChar;
            return fullTarget.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 2 つのデバイスパスが区切り文字や末尾スラッシュの差異を吸収して同一であるかを判定します
    /// </summary>
    /// <param name="path1">比較対象パス 1</param>
    /// <param name="path2">比較対象パス 2</param>
    /// <returns>同一パスを表す場合は <see langword="true"/></returns>
    public static bool AreDevicePathsEqual(string path1, string path2)
    {
        string norm1 = NormalizeComparableDevicePath(path1);
        string norm2 = NormalizeComparableDevicePath(path2);
        return string.Equals(norm1, norm2, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// デバイスパス文字列の親ディレクトリ部分を抽出します
    /// </summary>
    /// <param name="path">対象パス</param>
    /// <returns>親ディレクトリパス</returns>
    public static string GetParentDirectory(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return string.Empty;
        }

        path = path.TrimEnd('\\');
        int index = path.LastIndexOf('\\');
        if (index > 0)
        {
            return path.Substring(0, index);
        }

        if (index == 0)
        {
            return @"\";
        }

        return string.Empty;
    }

    /// <summary>
    /// 登録済み既定フォルダの有無および存在確認に基づき、初期遷移先ディレクトリパスを決定します
    /// </summary>
    /// <param name="savedDefaultFolder">登録済み既定フォルダパス（未登録時は空文字）</param>
    /// <param name="fallbackRootPath">フォールバック先のルートパス</param>
    /// <param name="directoryExists">対象パスが存在するかを返す判定関数</param>
    /// <param name="fellBackToRoot">登録済みフォルダが存在せずルートへフォールバックした場合は <see langword="true"/></param>
    /// <returns>初期遷移先ディレクトリパス</returns>
    public static string ResolveInitialDirectoryPath(
        string? savedDefaultFolder,
        string fallbackRootPath,
        Func<string, bool> directoryExists,
        out bool fellBackToRoot)
    {
        ArgumentNullException.ThrowIfNull(directoryExists);
        fellBackToRoot = false;
        if (string.IsNullOrWhiteSpace(savedDefaultFolder))
        {
            return fallbackRootPath;
        }

        try
        {
            if (directoryExists(savedDefaultFolder))
            {
                return savedDefaultFolder;
            }
        }
        catch
        {
            // 存在確認に失敗した場合は安全にルートへフォールバック
        }

        fellBackToRoot = true;
        return fallbackRootPath;
    }

    /// <summary>
    /// 逆転送時の既定保存先フォルダ（最終ライブラリパス優先、未設定時はマイミュージック）を解決します
    /// </summary>
    /// <param name="settingsService">設定サービス（任意）</param>
    /// <param name="fileSystemService">ローカルファイルシステム操作サービス（省略時は既定実装を使用）</param>
    /// <returns>既定の保存先フォルダパス（存在しない場合は <see langword="null"/>）</returns>
    public static string? ResolveDefaultImportDirectory(
        ISettingsService? settingsService,
        IFileSystemService? fileSystemService = null)
    {
        var fs = fileSystemService ?? DefaultFileSystemService.Instance;
        try
        {
            string? libraryPath = settingsService == null
                ? null
                : SettingsServiceSyncBridge.LoadSettings(settingsService)?.Library.LastLibraryPath?.Value;
            if (!string.IsNullOrWhiteSpace(libraryPath) && fs.DirectoryExists(libraryPath))
            {
                return libraryPath;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"既定の取り込み先ライブラリフォルダ取得に失敗しました: {ex.Message}");
        }

        string myMusic = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        return !string.IsNullOrWhiteSpace(myMusic) && fs.DirectoryExists(myMusic) ? myMusic : null;
    }

    /// <summary>
    /// 指定された取り込み先フォルダが現在の PC ライブラリフォルダ配下に属するかどうかを判定します
    /// </summary>
    /// <param name="destinationRoot">取り込み先ルートフォルダパス</param>
    /// <param name="settingsService">設定サービス（任意）</param>
    /// <returns>ライブラリフォルダ配下（または設定未注入時）である場合は <see langword="true"/></returns>
    public static bool IsDestinationWithinLibrary(string destinationRoot, ISettingsService? settingsService)
    {
        if (settingsService == null)
        {
            return true;
        }

        try
        {
            string? libraryPath = SettingsServiceSyncBridge.LoadSettings(settingsService)?.Library.LastLibraryPath?.Value;
            if (string.IsNullOrWhiteSpace(libraryPath))
            {
                return false;
            }

            return IsPathWithinDirectory(destinationRoot, libraryPath);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"ライブラリフォルダ配下判定に失敗しました: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// デバイストラックから Windows ファイルシステムへ安全に保存可能なファイル名を解決します
    /// </summary>
    /// <param name="track">対象デバイストラック</param>
    /// <returns>サニタイズ済みファイル名（無効なパス・相対セグメントの場合は空文字列）</returns>
    public static string ResolveImportFileName(DeviceTrack? track)
    {
        if (track == null)
        {
            return string.Empty;
        }

        string raw = !string.IsNullOrWhiteSpace(track.Path)
            ? track.Path
            : (track.Title ?? string.Empty);

        string normalized = raw.Replace('/', '\\');
        if (string.IsNullOrWhiteSpace(normalized) || normalized.EndsWith('\\'))
        {
            return string.Empty;
        }

        int lastSep = normalized.LastIndexOf('\\');
        string segment = (lastSep >= 0 ? normalized[(lastSep + 1)..] : normalized).Trim();
        if (string.IsNullOrEmpty(segment) || segment == "." || segment == "..")
        {
            return string.Empty;
        }

        int dotIndex = segment.LastIndexOf('.');
        string rawBase = dotIndex > 0 ? segment[..dotIndex] : segment;
        string rawExt = dotIndex > 0 ? segment[dotIndex..] : string.Empty;

        string sanitizedBase = SanitizeSinglePathSegment(rawBase).TrimEnd(' ', '.');
        string sanitizedExt = string.IsNullOrEmpty(rawExt)
            ? string.Empty
            : "." + SanitizeSinglePathSegment(rawExt[1..]).TrimEnd(' ', '.');
        if (sanitizedExt == ".")
        {
            sanitizedExt = string.Empty;
        }

        string combined = (sanitizedBase + sanitizedExt).TrimEnd(' ', '.');
        if (string.IsNullOrEmpty(sanitizedBase)
            || string.IsNullOrEmpty(combined)
            || combined == "."
            || combined == "..")
        {
            return string.Empty;
        }

        return combined;
    }

    /// <summary>
    /// デバイス楽曲の逆転送時に保存先アーティストフォルダ名を解決します
    /// </summary>
    /// <param name="album">対象デバイスアルバム</param>
    /// <param name="track">対象デバイストラック</param>
    /// <returns>解決されたアーティスト名</returns>
    internal static string ResolveImportArtistName(DeviceAlbum album, DeviceTrack track)
    {
        if (!string.IsNullOrWhiteSpace(album.Artist)
            && !string.Equals(album.Artist.Trim(), "Various Artists", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(album.Artist.Trim(), "Unknown Artist", StringComparison.OrdinalIgnoreCase))
        {
            return album.Artist.Trim();
        }

        string albumDir = GetParentDirectory(track.Path);
        string artistDir = GetParentDirectory(albumDir);
        string fromPath = !string.IsNullOrEmpty(artistDir) ? Path.GetFileName(artistDir) : string.Empty;
        if (!string.IsNullOrWhiteSpace(fromPath))
        {
            return fromPath;
        }

        if (!string.IsNullOrWhiteSpace(album.Artist))
        {
            return album.Artist.Trim();
        }

        return !string.IsNullOrWhiteSpace(track.Artist) ? track.Artist.Trim() : "Unknown Artist";
    }

    /// <summary>
    /// デバイス楽曲の逆転送時に保存先アルバムフォルダ名を解決します
    /// </summary>
    /// <param name="album">対象デバイスアルバム</param>
    /// <param name="track">対象デバイストラック</param>
    /// <returns>解決されたアルバム名</returns>
    internal static string ResolveImportAlbumName(DeviceAlbum album, DeviceTrack track)
    {
        if (!string.IsNullOrWhiteSpace(album.Title))
        {
            return album.Title.Trim();
        }

        string albumDir = GetParentDirectory(track.Path);
        string fromPath = !string.IsNullOrEmpty(albumDir) ? Path.GetFileName(albumDir) : string.Empty;
        return !string.IsNullOrWhiteSpace(fromPath) ? fromPath : "Unknown Album";
    }

    private static string SanitizeSinglePathSegment(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        char[] invalidChars = Path.GetInvalidFileNameChars();
        return string.Create(value.Length, (value, invalidChars), static (span, state) =>
        {
            for (int i = 0; i < state.value.Length; i++)
            {
                char c = state.value[i];
                span[i] = Array.IndexOf(state.invalidChars, c) >= 0 || c == ':' ? '_' : c;
            }
        });
    }

    private static string NormalizeComparableDevicePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        string normalized = path.Trim().Replace('/', '\\');
        if (normalized == @"\")
        {
            return @"\";
        }

        return normalized.TrimEnd('\\');
    }
}
