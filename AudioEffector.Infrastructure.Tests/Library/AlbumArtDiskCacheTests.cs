using System;
using System.IO;
using AudioEffector.Application.Common;
using AudioEffector.Infrastructure.Library;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Library;

/// <summary>
/// AlbumArtDiskCacheのサムネイル保存・取得・更新検知・破損処理・LRUクレンジングを検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class AlbumArtDiskCacheTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _dataDir;
    private readonly string _musicDir;
    private readonly DataDirectoryProvider _dataDirectoryProvider;

    public AlbumArtDiskCacheTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"AlbumArtDiskCacheTests_{Guid.NewGuid():N}");
        _dataDir = Path.Combine(_tempRoot, "Data");
        _musicDir = Path.Combine(_tempRoot, "Music");
        Directory.CreateDirectory(_dataDir);
        Directory.CreateDirectory(_musicDir);
        _dataDirectoryProvider = new DataDirectoryProvider(_dataDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // 一時フォルダ削除失敗は無視
        }
    }

    /// <summary>
    /// サムネイルを保存した後、同一の音声ファイルとデコード幅でキャッシュヒットすることを検証します。
    /// </summary>
    [Fact]
    public void SaveAndTryGet_同一ファイルとデコード幅指定_保存したバイト列が返ること()
    {
        // Arrange
        string audioPath = Path.Combine(_musicDir, "song1.flac");
        File.WriteAllText(audioPath, "audio-content");
        byte[] expected = [0xFF, 0xD8, 0xFF, 0xE0, 0x11, 0x22, 0x33];
        var sut = new AlbumArtDiskCache(_dataDirectoryProvider);

        // Act
        sut.SaveThumbnailBytes(audioPath, 150, expected);
        byte[]? actual = sut.TryGetThumbnailBytes(audioPath, 150);

        // Assert
        Assert.NotNull(actual);
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// 音声ファイルの更新日時やサイズが変化した場合、キャッシュキーが変化してキャッシュミスすることを検証します。
    /// </summary>
    [Fact]
    public void TryGetThumbnailBytes_音声ファイルの更新日時変更時_別キーとなりキャッシュミスすること()
    {
        // Arrange
        string audioPath = Path.Combine(_musicDir, "song_updated.flac");
        File.WriteAllText(audioPath, "audio-v1");
        byte[] cached = [0xFF, 0xD8, 0xFF, 0xD9];
        var sut = new AlbumArtDiskCache(_dataDirectoryProvider);
        sut.SaveThumbnailBytes(audioPath, 150, cached);
        Assert.NotNull(sut.TryGetThumbnailBytes(audioPath, 150));

        // Act: 更新日時とサイズを変更
        File.WriteAllText(audioPath, "audio-v2-modified");
        File.SetLastWriteTimeUtc(audioPath, DateTime.UtcNow.AddMinutes(5));
        byte[]? afterUpdate = sut.TryGetThumbnailBytes(audioPath, 150);

        // Assert
        Assert.Null(afterUpdate);
    }

    /// <summary>
    /// 0バイトの破損キャッシュファイルが存在する場合、自動削除してnullを返すことを検証します。
    /// </summary>
    [Fact]
    public void TryGetThumbnailBytes_0バイト破損キャッシュ存在時_破損ファイルを削除してnullを返すこと()
    {
        // Arrange
        string audioPath = Path.Combine(_musicDir, "corrupt.flac");
        File.WriteAllText(audioPath, "audio-data");
        var sut = new AlbumArtDiskCache(_dataDirectoryProvider);
        Directory.CreateDirectory(sut.CacheDirectory);
        var info = new FileInfo(audioPath);
        string cacheFile = Path.Combine(
            sut.CacheDirectory,
            AlbumArtDiskCache.ComputeCacheFileName(audioPath, info.LastWriteTimeUtc, info.Length, 150));
        File.WriteAllBytes(cacheFile, []);

        // Act
        byte[]? actual = sut.TryGetThumbnailBytes(audioPath, 150);

        // Assert
        Assert.Null(actual);
        Assert.False(File.Exists(cacheFile));
    }

    /// <summary>
    /// キャッシュ件数が上限を超過した際、CleanupIfNeededで古いファイルからLRUクレンジングされることを検証します。
    /// </summary>
    [Fact]
    public void CleanupIfNeeded_ファイル数上限超過時_古いファイルから削除され新しいファイルが残ること()
    {
        // Arrange
        var sut = new AlbumArtDiskCache(
            _dataDirectoryProvider,
            maxFileCount: 5,
            maxTotalSizeBytes: 1024 * 1024,
            cleanupCheckIntervalWrites: 100);
        Directory.CreateDirectory(sut.CacheDirectory);

        DateTime baseUtc = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        string[] cacheFiles = new string[6];
        for (int i = 0; i < 6; i++)
        {
            string f = Path.Combine(sut.CacheDirectory, $"item_{i:D2}.jpg");
            File.WriteAllBytes(f, [1, 2, 3, 4]);
            File.SetLastWriteTimeUtc(f, baseUtc.AddMinutes(i));
            cacheFiles[i] = f;
        }

        // Act
        sut.CleanupIfNeeded();

        // Assert: 上限 5 の 80% = 4 件まで削減され、最古の 2 件（0, 1）が削除、新しい 4 件（2〜5）が残ること
        Assert.False(File.Exists(cacheFiles[0]));
        Assert.False(File.Exists(cacheFiles[1]));
        Assert.True(File.Exists(cacheFiles[2]));
        Assert.True(File.Exists(cacheFiles[3]));
        Assert.True(File.Exists(cacheFiles[4]));
        Assert.True(File.Exists(cacheFiles[5]));
    }

    /// <summary>
    /// Clearを呼び出した際、キャッシュディレクトリ内のサムネイルファイルがすべて削除されることを検証します。
    /// </summary>
    [Fact]
    public void Clear_呼び出し時_全キャッシュファイルが削除されること()
    {
        // Arrange
        string audioPath = Path.Combine(_musicDir, "clear_target.flac");
        File.WriteAllText(audioPath, "audio");
        var sut = new AlbumArtDiskCache(_dataDirectoryProvider);
        sut.SaveThumbnailBytes(audioPath, 150, [0xFF, 0xD8, 0xFF, 0xD9]);
        Assert.NotEmpty(Directory.GetFiles(sut.CacheDirectory, "*.jpg"));

        // Act
        sut.Clear();

        // Assert
        Assert.Empty(Directory.GetFiles(sut.CacheDirectory, "*.jpg"));
    }
}
