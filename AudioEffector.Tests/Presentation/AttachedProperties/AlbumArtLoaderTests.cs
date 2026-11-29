using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AudioEffector.Application.Common;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Presentation.AttachedProperties;
using Xunit;
using PresentationAlbumArtLoader = AudioEffector.Presentation.AttachedProperties.AlbumArtLoader;

namespace AudioEffector.Tests.Presentation.AttachedProperties;

[CollectionDefinition("AlbumArtLoaderStaticTests", DisableParallelization = true)]
public sealed class AlbumArtLoaderStaticTestGroup
{
}

/// <summary>
/// Presentation層 AlbumArtLoader の3階層キャッシュ（L1 O(1) LRUメモリ → L2 ディスク → L3 抽出）および破損フォールバックを検証するテストクラス
/// </summary>
[Collection("AlbumArtLoaderStaticTests")]
public sealed class AlbumArtLoaderTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _dataDir;
    private readonly string _musicDir;
    private readonly byte[] _validPngBytes;

    public AlbumArtLoaderTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"PresentationAlbumArtTests_{Guid.NewGuid():N}");
        _dataDir = Path.Combine(_tempRoot, "Data");
        _musicDir = Path.Combine(_tempRoot, "Music");
        Directory.CreateDirectory(_dataDir);
        Directory.CreateDirectory(_musicDir);

        _validPngBytes = CreateValidPngBytes(4, 4);
        ResetStaticLoaderState();
    }

    public void Dispose()
    {
        ResetStaticLoaderState();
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

    private static void ResetStaticLoaderState()
    {
        PresentationAlbumArtLoader.ConfigureDiskCache(null);
        PresentationAlbumArtLoader.RawPictureExtractorOverride = null;
        PresentationAlbumArtLoader.MaxMemoryCacheSize = PresentationAlbumArtLoader.DefaultMaxCacheSize;
        PresentationAlbumArtLoader.ClearMemoryCache();
    }

    private static byte[] CreateValidPngBytes(int width, int height)
    {
        byte[] pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 0x20;
            pixels[i + 1] = 0x80;
            pixels[i + 2] = 0xFF;
            pixels[i + 3] = 0xFF;
        }

        BitmapSource bitmap = BitmapSource.Create(
            width,
            height,
            96,
            96,
            PixelFormats.Bgra32,
            palette: null,
            pixels,
            stride: width * 4);
        bitmap.Freeze();

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// 初回ミスでL3抽出・L2ディスク保存された後、メモリキャッシュをクリアしても2回目はL2ディスクからヒットしL3抽出が呼ばれないことを検証します。
    /// </summary>
    [Fact]
    public async Task LoadImageAsync_初回抽出後メモリクリアしても_2回目はディスクキャッシュからヒットし抽出器を呼ばないこと()
    {
        // Arrange
        string audioPath = Path.Combine(_musicDir, "track_disk_hit.flac");
        await File.WriteAllTextAsync(audioPath, "dummy audio");
        var diskCache = new AlbumArtDiskCache(new DataDirectoryProvider(_dataDir));
        PresentationAlbumArtLoader.ConfigureDiskCache(diskCache);

        int extractCount = 0;
        PresentationAlbumArtLoader.RawPictureExtractorOverride = _ =>
        {
            Interlocked.Increment(ref extractCount);
            return _validPngBytes;
        };

        // Act 1: 初回（L1ミス → L2ミス → L3抽出＆L2保存）
        BitmapImage? first = await PresentationAlbumArtLoader.LoadImageAsync(audioPath);

        // Act 2: L1 メモリクリア後に再読み込み（L1ミス → L2ヒット）
        PresentationAlbumArtLoader.ClearMemoryCache();
        BitmapImage? second = await PresentationAlbumArtLoader.LoadImageAsync(audioPath);

        // Assert
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.True(first.IsFrozen);
        Assert.True(second.IsFrozen);
        Assert.Equal(1, extractCount);
    }

    /// <summary>
    /// L2ディスクキャッシュが破損している場合、破損ファイルを削除してL3抽出へフォールバックし正常復旧することを検証します。
    /// </summary>
    [Fact]
    public async Task LoadImageAsync_ディスクキャッシュ破損時_破損ファイル削除後にL3抽出へフォールバック復旧すること()
    {
        // Arrange
        string audioPath = Path.Combine(_musicDir, "track_corrupt_disk.flac");
        await File.WriteAllTextAsync(audioPath, "dummy audio");
        var diskCache = new AlbumArtDiskCache(new DataDirectoryProvider(_dataDir));
        // 破損バイト列をディスクキャッシュへ事前配置
        diskCache.SaveThumbnailBytes(audioPath, PresentationAlbumArtLoader.ThumbnailDecodePixelWidth, [0x01, 0x02, 0x03, 0x04]);
        PresentationAlbumArtLoader.ConfigureDiskCache(diskCache);

        int extractCount = 0;
        PresentationAlbumArtLoader.RawPictureExtractorOverride = _ =>
        {
            Interlocked.Increment(ref extractCount);
            return _validPngBytes;
        };

        // Act
        BitmapImage? recovered = await PresentationAlbumArtLoader.LoadImageAsync(audioPath);

        // Assert: L3 フォールバックが 1 回走り正常デコード・再保存され、以降は L2 ヒットすること
        Assert.NotNull(recovered);
        Assert.True(recovered.IsFrozen);
        Assert.Equal(1, extractCount);

        PresentationAlbumArtLoader.ClearMemoryCache();
        BitmapImage? afterRepair = await PresentationAlbumArtLoader.LoadImageAsync(audioPath);
        Assert.NotNull(afterRepair);
        Assert.Equal(1, extractCount);
    }

    /// <summary>
    /// L1のO(1) LRUメモリキャッシュが上限を超過した際、直近アクセスされたエントリが残り最古エントリが追い出されることを検証します。
    /// </summary>
    [Fact]
    public async Task LoadImageAsync_メモリキャッシュ上限超過時_LRU順序で最古エントリが追い出されること()
    {
        // Arrange
        PresentationAlbumArtLoader.MaxMemoryCacheSize = 2;
        PresentationAlbumArtLoader.RawPictureExtractorOverride = _ => _validPngBytes;

        string p1 = Path.Combine(_musicDir, "lru1.flac");
        string p2 = Path.Combine(_musicDir, "lru2.flac");
        string p3 = Path.Combine(_musicDir, "lru3.flac");

        // Act: p1, p2 を登録 → p1 を再参照して最新化 → p3 を追加（p2 が追い出されるはず）
        Assert.NotNull(await PresentationAlbumArtLoader.LoadImageAsync(p1));
        Assert.NotNull(await PresentationAlbumArtLoader.LoadImageAsync(p2));
        Assert.NotNull(await PresentationAlbumArtLoader.LoadImageAsync(p1));
        Assert.NotNull(await PresentationAlbumArtLoader.LoadImageAsync(p3));

        // Assert
        Assert.Equal(2, PresentationAlbumArtLoader.MemoryCacheCount);
        Assert.True(PresentationAlbumArtLoader.ContainsInMemoryCache(p1));
        Assert.False(PresentationAlbumArtLoader.ContainsInMemoryCache(p2));
        Assert.True(PresentationAlbumArtLoader.ContainsInMemoryCache(p3));
    }
}
