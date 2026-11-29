using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using AudioEffector.Application.Common;

namespace AudioEffector.Infrastructure.Library;

/// <summary>
/// 縮小済みアルバムアートワークサムネイルをデータディレクトリ配下（<c>cache/album_art</c>）へ永続化するディスクキャッシュ実装
/// </summary>
public sealed class AlbumArtDiskCache : IAlbumArtDiskCache
{
    /// <summary>ディスクキャッシュの既定最大ファイル数</summary>
    public const int DefaultMaxDiskCacheFileCount = 2000;

    /// <summary>ディスクキャッシュの既定最大合計サイズ（100 MB）</summary>
    public const long DefaultMaxDiskCacheSizeBytes = 100L * 1024 * 1024;

    /// <summary>クレンジング判定を実行する既定書き込み間隔回数</summary>
    public const int DefaultCleanupCheckIntervalWrites = 50;

    private const double DiskCacheEvictionRatio = 0.20;

    private readonly IDataDirectoryProvider _dataDirectoryProvider;
    private readonly int _maxFileCount;
    private readonly long _maxTotalSizeBytes;
    private readonly int _cleanupCheckIntervalWrites;
    private readonly object _cleanupLock = new();
    private int _writeCounter;

    /// <summary>
    /// <see cref="AlbumArtDiskCache"/> を初期化します。
    /// </summary>
    /// <param name="dataDirectoryProvider">データディレクトリ解決プロバイダ</param>
    /// <param name="maxFileCount">最大キャッシュファイル数</param>
    /// <param name="maxTotalSizeBytes">最大合計キャッシュサイズ（バイト）</param>
    /// <param name="cleanupCheckIntervalWrites">クレンジング判定を実行する書き込み間隔回数</param>
    public AlbumArtDiskCache(
        IDataDirectoryProvider dataDirectoryProvider,
        int maxFileCount = DefaultMaxDiskCacheFileCount,
        long maxTotalSizeBytes = DefaultMaxDiskCacheSizeBytes,
        int cleanupCheckIntervalWrites = DefaultCleanupCheckIntervalWrites)
    {
        _dataDirectoryProvider = dataDirectoryProvider ?? throw new ArgumentNullException(nameof(dataDirectoryProvider));
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFileCount, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxTotalSizeBytes, 1L);
        ArgumentOutOfRangeException.ThrowIfLessThan(cleanupCheckIntervalWrites, 1);

        _maxFileCount = maxFileCount;
        _maxTotalSizeBytes = maxTotalSizeBytes;
        _cleanupCheckIntervalWrites = cleanupCheckIntervalWrites;
    }

    /// <summary>
    /// 現在のサムネイルキャッシュディレクトリパスを取得します。
    /// </summary>
    public string CacheDirectory => Path.Combine(_dataDirectoryProvider.DataDirectory, "cache", "album_art");

    /// <summary>
    /// ファイルパス・最終更新日時・ファイルサイズ・デコード幅から決定的なキャッシュファイル名（SHA-256 先頭 32 hex 文字 + .jpg）を生成します。
    /// </summary>
    /// <param name="audioFilePath">元の音声ファイルパス</param>
    /// <param name="lastWriteTimeUtc">音声ファイルの最終更新日時（UTC）</param>
    /// <param name="fileSizeBytes">音声ファイルのサイズ（バイト）</param>
    /// <param name="decodePixelWidth">サムネイルのデコード幅（ピクセル）</param>
    /// <returns>キャッシュファイル名</returns>
    public static string ComputeCacheFileName(
        string audioFilePath,
        DateTime lastWriteTimeUtc,
        long fileSizeBytes,
        int decodePixelWidth)
    {
        string normalizedPath;
        try
        {
            normalizedPath = Path.GetFullPath(audioFilePath).ToLowerInvariant();
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            normalizedPath = audioFilePath.ToLowerInvariant();
        }

        string rawKey = string.Create(
            CultureInfo.InvariantCulture,
            $"{normalizedPath}|{lastWriteTimeUtc.ToUniversalTime().Ticks}|{fileSizeBytes}|{decodePixelWidth}");
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawKey));
        string hex = Convert.ToHexString(hash, 0, 16).ToLowerInvariant();
        return $"{hex}.jpg";
    }

    /// <inheritdoc />
    public byte[]? TryGetThumbnailBytes(string audioFilePath, int decodePixelWidth)
    {
        string? cachePath = TryResolveCacheFilePath(audioFilePath, decodePixelWidth);
        if (string.IsNullOrEmpty(cachePath) || !File.Exists(cachePath))
        {
            return null;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(cachePath);
            if (bytes.Length == 0)
            {
                TryDeleteFile(cachePath);
                return null;
            }

            try
            {
                File.SetLastWriteTimeUtc(cachePath, DateTime.UtcNow);
            }
            catch
            {
                // LRU タイムスタンプ更新失敗は読み出し自体を失敗させない
            }

            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDeleteFile(cachePath);
            return null;
        }
    }

    /// <inheritdoc />
    public void SaveThumbnailBytes(string audioFilePath, int decodePixelWidth, byte[] imageBytes)
    {
        if (imageBytes is null || imageBytes.Length == 0)
        {
            return;
        }

        string? cachePath = TryResolveCacheFilePath(audioFilePath, decodePixelWidth);
        if (string.IsNullOrEmpty(cachePath))
        {
            return;
        }

        string? tempPath = null;
        try
        {
            string dir = CacheDirectory;
            Directory.CreateDirectory(dir);

            tempPath = $"{cachePath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(tempPath, imageBytes);
            File.Move(tempPath, cachePath, overwrite: true);
            tempPath = null;

            int writes = Interlocked.Increment(ref _writeCounter);
            if (writes % _cleanupCheckIntervalWrites == 0)
            {
                CleanupIfNeeded();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            // キャッシュ書き込み失敗時も表示自体は継続する
            if (tempPath is not null)
            {
                TryDeleteFile(tempPath);
            }
        }
    }

    /// <inheritdoc />
    public void DeleteThumbnail(string audioFilePath, int decodePixelWidth)
    {
        string? cachePath = TryResolveCacheFilePath(audioFilePath, decodePixelWidth);
        if (!string.IsNullOrEmpty(cachePath))
        {
            TryDeleteFile(cachePath);
        }
    }

    /// <inheritdoc />
    public void CleanupIfNeeded()
    {
        lock (_cleanupLock)
        {
            try
            {
                string dir = CacheDirectory;
                if (!Directory.Exists(dir))
                {
                    return;
                }

                var dirInfo = new DirectoryInfo(dir);
                List<FileInfo> files = dirInfo.EnumerateFiles("*.jpg", SearchOption.TopDirectoryOnly).ToList();
                long totalBytes = files.Sum(f => SafeGetLength(f));

                if (files.Count <= _maxFileCount && totalBytes <= _maxTotalSizeBytes)
                {
                    return;
                }

                int targetCount = Math.Max(0, (int)(_maxFileCount * (1.0 - DiskCacheEvictionRatio)));
                long targetBytes = Math.Max(0L, (long)(_maxTotalSizeBytes * (1.0 - DiskCacheEvictionRatio)));

                files.Sort((a, b) => SafeGetLastWriteTimeUtc(a).CompareTo(SafeGetLastWriteTimeUtc(b)));

                int remainingCount = files.Count;
                long remainingBytes = totalBytes;

                foreach (var file in files)
                {
                    if (remainingCount <= targetCount && remainingBytes <= targetBytes)
                    {
                        break;
                    }

                    long length = SafeGetLength(file);
                    if (TryDeleteFile(file.FullName))
                    {
                        remainingCount--;
                        remainingBytes = Math.Max(0L, remainingBytes - length);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // クレンジング失敗でアプリ動作を止めない
            }
        }
    }

    /// <inheritdoc />
    public void Clear()
    {
        lock (_cleanupLock)
        {
            try
            {
                string dir = CacheDirectory;
                if (!Directory.Exists(dir))
                {
                    return;
                }

                foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly))
                {
                    TryDeleteFile(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // クリア失敗は無視
            }
        }
    }

    private string? TryResolveCacheFilePath(string audioFilePath, int decodePixelWidth)
    {
        if (string.IsNullOrWhiteSpace(audioFilePath) || decodePixelWidth <= 0)
        {
            return null;
        }

        try
        {
            var info = new FileInfo(audioFilePath);
            if (!info.Exists)
            {
                return null;
            }

            string fileName = ComputeCacheFileName(audioFilePath, info.LastWriteTimeUtc, info.Length, decodePixelWidth);
            return Path.Combine(CacheDirectory, fileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static long SafeGetLength(FileInfo file)
    {
        try
        {
            return file.Length;
        }
        catch
        {
            return 0L;
        }
    }

    private static DateTime SafeGetLastWriteTimeUtc(FileInfo file)
    {
        try
        {
            return file.LastWriteTimeUtc;
        }
        catch
        {
            return DateTime.MinValue;
        }
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }
}
