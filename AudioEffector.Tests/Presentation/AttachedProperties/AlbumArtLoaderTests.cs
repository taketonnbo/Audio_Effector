using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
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
[Trait("Category", "Integration")]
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
        PresentationAlbumArtLoader.MaxConcurrency = PresentationAlbumArtLoader.DefaultMaxConcurrency;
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

    /// <summary>
    /// 20件の異なるファイルパスを同時要求しても、同時実行数がMaxConcurrency（既定4）を超過しないことを検証します。
    /// </summary>
    [Fact]
    public async Task LoadImageAsync_20件同時要求時_同時実行数がMaxConcurrencyを超過しないこと()
    {
        // Arrange
        PresentationAlbumArtLoader.MaxConcurrency = PresentationAlbumArtLoader.DefaultMaxConcurrency;
        int currentConcurrency = 0;
        int peakConcurrency = 0;

        PresentationAlbumArtLoader.RawPictureExtractorOverride = _ =>
        {
            int active = Interlocked.Increment(ref currentConcurrency);
            while (true)
            {
                int observed = Volatile.Read(ref peakConcurrency);
                if (active <= observed || Interlocked.CompareExchange(ref peakConcurrency, active, observed) == observed)
                {
                    break;
                }
            }

            Thread.Sleep(25);
            Interlocked.Decrement(ref currentConcurrency);
            return _validPngBytes;
        };

        var paths = Enumerable.Range(0, 20)
            .Select(i => Path.Combine(_musicDir, $"parallel_{i}.flac"))
            .ToArray();

        // Act
        BitmapImage?[] results = await Task.WhenAll(
            paths.Select(p => PresentationAlbumArtLoader.LoadImageAsync(p)));

        // Assert
        Assert.All(results, img =>
        {
            Assert.NotNull(img);
            Assert.True(img!.IsFrozen);
        });
        Assert.InRange(peakConcurrency, 1, PresentationAlbumArtLoader.DefaultMaxConcurrency);
        Assert.Equal(0, PresentationAlbumArtLoader.InFlightLoadCount);
    }

    /// <summary>
    /// 同一パスへ同時に5並列で要求した場合、インフライト共有により抽出処理が1回のみ実行されることを検証します。
    /// </summary>
    [Fact]
    public async Task LoadImageAsync_同一パス同時5並列要求時_インフライト共有により抽出処理が1回のみ呼ばれること()
    {
        // Arrange
        string audioPath = Path.Combine(_musicDir, "shared_inflight.flac");
        int extractCount = 0;
        using var enteredSignal = new ManualResetEventSlim(false);
        using var releaseSignal = new ManualResetEventSlim(false);

        PresentationAlbumArtLoader.RawPictureExtractorOverride = _ =>
        {
            Interlocked.Increment(ref extractCount);
            enteredSignal.Set();
            releaseSignal.Wait(TimeSpan.FromSeconds(5));
            return _validPngBytes;
        };

        // Act
        var tasks = Enumerable.Range(0, 5)
            .Select(_ => PresentationAlbumArtLoader.LoadImageAsync(audioPath))
            .ToArray();

        Assert.True(enteredSignal.Wait(TimeSpan.FromSeconds(5)));
        releaseSignal.Set();

        BitmapImage?[] results = await Task.WhenAll(tasks);

        // Assert
        Assert.Equal(1, extractCount);
        Assert.All(results, img => Assert.NotNull(img));
        Assert.All(results, img => Assert.Same(results[0], img));
        Assert.Equal(0, PresentationAlbumArtLoader.InFlightLoadCount);
    }

    /// <summary>
    /// セマフォ待機中の単独要求がキャンセルされた場合、OperationCanceledExceptionで中断され抽出処理が実行されないことを検証します。
    /// </summary>
    [Fact]
    public async Task LoadImageAsync_セマフォ待機中の単独要求キャンセル時_抽出処理を実行せず中断すること()
    {
        // Arrange
        PresentationAlbumArtLoader.MaxConcurrency = 1;
        string blockingPath = Path.Combine(_musicDir, "blocking.flac");
        string queuedPath = Path.Combine(_musicDir, "queued_cancelled.flac");

        int queuedExtractCount = 0;
        using var blockingEntered = new ManualResetEventSlim(false);
        using var releaseBlocking = new ManualResetEventSlim(false);

        PresentationAlbumArtLoader.RawPictureExtractorOverride = path =>
        {
            if (string.Equals(path, blockingPath, StringComparison.OrdinalIgnoreCase))
            {
                blockingEntered.Set();
                releaseBlocking.Wait(TimeSpan.FromSeconds(5));
                return _validPngBytes;
            }

            Interlocked.Increment(ref queuedExtractCount);
            return _validPngBytes;
        };

        Task<BitmapImage?> blockingTask = PresentationAlbumArtLoader.LoadImageAsync(blockingPath);
        Assert.True(blockingEntered.Wait(TimeSpan.FromSeconds(5)));

        using var cts = new CancellationTokenSource();
        Task<BitmapImage?> queuedTask = PresentationAlbumArtLoader.LoadImageAsync(queuedPath, cts.Token);

        // Act
        cts.Cancel();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queuedTask);

        releaseBlocking.Set();
        BitmapImage? blockingResult = await blockingTask;
        Assert.NotNull(blockingResult);
        Assert.Equal(0, queuedExtractCount);
        Assert.Equal(0, PresentationAlbumArtLoader.InFlightLoadCount);
    }

    /// <summary>
    /// 同一パスを共有待機中の2リクエストのうち1つだけキャンセルされても、他方の待機者が巻き添えキャンセルされず正常完了することを検証します。
    /// </summary>
    [Fact]
    public async Task LoadImageAsync_共有待機者のうち1人のみキャンセル時_他方の待機者が正常に画像を取得できること()
    {
        // Arrange
        string sharedPath = Path.Combine(_musicDir, "shared_partial_cancel.flac");
        int extractCount = 0;
        using var enteredSignal = new ManualResetEventSlim(false);
        using var releaseSignal = new ManualResetEventSlim(false);

        PresentationAlbumArtLoader.RawPictureExtractorOverride = _ =>
        {
            Interlocked.Increment(ref extractCount);
            enteredSignal.Set();
            releaseSignal.Wait(TimeSpan.FromSeconds(5));
            return _validPngBytes;
        };

        using var cancelOneCts = new CancellationTokenSource();
        Task<BitmapImage?> waiter1 = PresentationAlbumArtLoader.LoadImageAsync(sharedPath, cancelOneCts.Token);
        Task<BitmapImage?> waiter2 = PresentationAlbumArtLoader.LoadImageAsync(sharedPath);

        Assert.True(enteredSignal.Wait(TimeSpan.FromSeconds(5)));

        // Act: waiter1 のみキャンセルし、その後共有デコードを完了させる
        cancelOneCts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter1);

        releaseSignal.Set();
        BitmapImage? result2 = await waiter2;

        // Assert
        Assert.NotNull(result2);
        Assert.True(result2.IsFrozen);
        Assert.Equal(1, extractCount);
        Assert.Equal(0, PresentationAlbumArtLoader.InFlightLoadCount);
    }

    /// <summary>
    /// Unloadedイベントで進行中読み込みがキャンセルされた後、再度Loadedイベントが発火した際に読み込みが再開され画像が反映されることを検証します。
    /// </summary>
    [Fact]
    public void SourcePath_Unloadedで進行中読み込みキャンセル後のLoaded再発火時_読み込みが再開され画像が反映されること()
    {
        // Arrange
        PresentationAlbumArtLoader.MaxConcurrency = 1;
        string blockingPath = Path.Combine(_musicDir, "sta_blocking.flac");
        string targetPath = Path.Combine(_musicDir, "sta_target_reload.flac");

        byte[] targetPngBytes = CreateValidPngBytes(200, 200);
        int targetExtractCount = 0;
        using var blockingEntered = new ManualResetEventSlim(false);
        using var releaseBlocking = new ManualResetEventSlim(false);

        PresentationAlbumArtLoader.RawPictureExtractorOverride = path =>
        {
            if (string.Equals(path, blockingPath, StringComparison.OrdinalIgnoreCase))
            {
                blockingEntered.Set();
                releaseBlocking.Wait(TimeSpan.FromSeconds(5));
                return _validPngBytes;
            }

            Interlocked.Increment(ref targetExtractCount);
            return targetPngBytes;
        };

        Task<BitmapImage?> blockingTask = PresentationAlbumArtLoader.LoadImageAsync(blockingPath);
        Assert.True(blockingEntered.Wait(TimeSpan.FromSeconds(5)));

        ImageSource? sourceAfterReload = null;

        // Act
        RunInStaThread(() =>
        {
            var sut = new Image();
            PresentationAlbumArtLoader.SetSourcePath(sut, targetPath);

            // セマフォ待機中に Unloaded を発火して進行中読み込みをキャンセル
            sut.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            PumpDispatcherUntil(() => PresentationAlbumArtLoader.InFlightLoadCount <= 1, timeoutMs: 2000);

            // ブロッキング解放後、Loaded を再発火して再開を確認
            releaseBlocking.Set();
            Assert.True(PumpDispatcherUntil(() => blockingTask.IsCompleted, timeoutMs: 5000));
            Assert.True(blockingTask.IsCompletedSuccessfully);
            Assert.Equal(0, targetExtractCount);

            sut.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            bool loaded = PumpDispatcherUntil(
                () => sut.Source is BitmapImage bmp && bmp.PixelWidth == PresentationAlbumArtLoader.ThumbnailDecodePixelWidth,
                timeoutMs: 3000);
            Assert.True(loaded);
            sourceAfterReload = sut.Source;
        });

        // Assert
        Assert.NotNull(sourceAfterReload);
        Assert.Equal(1, targetExtractCount);
        Assert.Equal(0, PresentationAlbumArtLoader.InFlightLoadCount);
    }

    /// <summary>
    /// 表示幅（DIP）と DPI スケールから解像度バケット（150 / 300 / 440）が適切に算出・正規化されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(100, 1.0, 150)]
    [InlineData(130, 1.0, 150)]
    [InlineData(130, 1.25, 300)]
    [InlineData(170, 1.0, 300)]
    [InlineData(170, 2.0, 440)]
    [InlineData(210, 1.0, 300)]
    [InlineData(210, 1.5, 440)]
    [InlineData(210, 2.0, 440)]
    [InlineData(0, 1.0, 150)]
    [InlineData(130, 0.0, 150)]
    public void ResolveDecodePixelWidth_表示幅とDPIスケール指定時_期待する解像度バケットを返すこと(
        double displayWidthDip,
        double dpiScale,
        int expectedBucket)
    {
        // Act
        int actual = PresentationAlbumArtLoader.ResolveDecodePixelWidth(displayWidthDip, dpiScale);

        // Assert
        Assert.Equal(expectedBucket, actual);
    }

    /// <summary>
    /// 同一音声ファイルに対して異なる解像度バケットを指定した際、L1/L2 キャッシュが解像度別キーで分離され、
    /// 各バケットに応じた解像度でデコード・再利用されることを検証します。
    /// </summary>
    [Fact]
    public async Task LoadImageAsync_異なる解像度バケット要求時_L1とL2キャッシュが独立保持され各解像度でデコードされること()
    {
        // Arrange
        string audioPath = Path.Combine(_musicDir, "multi_bucket.flac");
        await File.WriteAllTextAsync(audioPath, "dummy audio");
        byte[] highResPng = CreateValidPngBytes(600, 600);

        var diskCache = new AlbumArtDiskCache(new DataDirectoryProvider(_dataDir));
        PresentationAlbumArtLoader.ConfigureDiskCache(diskCache);

        int extractCount = 0;
        PresentationAlbumArtLoader.RawPictureExtractorOverride = _ =>
        {
            Interlocked.Increment(ref extractCount);
            return highResPng;
        };

        // Act 1: 150px と 300px と 440px をそれぞれロード（L3 抽出 + L2 保存 + L1 登録）
        BitmapImage? img150 = await PresentationAlbumArtLoader.LoadImageAsync(audioPath, 150);
        BitmapImage? img300 = await PresentationAlbumArtLoader.LoadImageAsync(audioPath, 300);
        BitmapImage? img440 = await PresentationAlbumArtLoader.LoadImageAsync(audioPath, 440);

        // Assert 1: すべて独立して L1 保持され、解像度も異なること
        Assert.NotNull(img150);
        Assert.NotNull(img300);
        Assert.NotNull(img440);
        Assert.Equal(150, img150!.PixelWidth);
        Assert.Equal(300, img300!.PixelWidth);
        Assert.Equal(440, img440!.PixelWidth);
        Assert.True(PresentationAlbumArtLoader.ContainsInMemoryCache(audioPath, 150));
        Assert.True(PresentationAlbumArtLoader.ContainsInMemoryCache(audioPath, 300));
        Assert.True(PresentationAlbumArtLoader.ContainsInMemoryCache(audioPath, 440));
        Assert.Equal(3, extractCount);

        // Act 2: L1 クリア後に再ロード（全バケットが L2 ディスクキャッシュから独立ヒットすること）
        PresentationAlbumArtLoader.ClearMemoryCache();
        BitmapImage? disk150 = await PresentationAlbumArtLoader.LoadImageAsync(audioPath, 150);
        BitmapImage? disk300 = await PresentationAlbumArtLoader.LoadImageAsync(audioPath, 300);
        BitmapImage? disk440 = await PresentationAlbumArtLoader.LoadImageAsync(audioPath, 440);

        // Assert 2
        Assert.NotNull(disk150);
        Assert.NotNull(disk300);
        Assert.NotNull(disk440);
        Assert.Equal(150, disk150!.PixelWidth);
        Assert.Equal(300, disk300!.PixelWidth);
        Assert.Equal(440, disk440!.PixelWidth);
        Assert.Equal(3, extractCount);
    }

    /// <summary>
    /// 元画像の幅が要求デコード幅以下の場合、不要なアップスケールを行わず元解像度のまま安全にデコードされることを検証します。
    /// </summary>
    [Fact]
    public async Task LoadImageAsync_元画像が要求幅以下の場合_アップスケールせず原寸でデコードされること()
    {
        // Arrange
        string audioPath = Path.Combine(_musicDir, "small_source.flac");
        byte[] smallPng = CreateValidPngBytes(120, 120);
        PresentationAlbumArtLoader.RawPictureExtractorOverride = _ => smallPng;

        // Act
        BitmapImage? decoded = await PresentationAlbumArtLoader.LoadImageAsync(audioPath, 440);

        // Assert
        Assert.NotNull(decoded);
        Assert.Equal(120, decoded!.PixelWidth);
        Assert.Equal(120, decoded.PixelHeight);
    }

    /// <summary>
    /// DecodePixelWidth 添付プロパティをより高い解像度バケットへ変更した際、再ロードがトリガーされて高解像度画像へ差し替わることを検証します。
    /// </summary>
    [Fact]
    public void DecodePixelWidth_高解像度バケットへ変更時_再ロードされ高解像度BitmapImageへ更新されること()
    {
        // Arrange
        string audioPath = Path.Combine(_musicDir, "dynamic_resize.flac");
        byte[] highResPng = CreateValidPngBytes(500, 500);
        PresentationAlbumArtLoader.RawPictureExtractorOverride = _ => highResPng;

        int widthBefore = 0;
        int widthAfter = 0;

        // Act
        RunInStaThread(() =>
        {
            var sut = new Image();
            PresentationAlbumArtLoader.SetDecodePixelWidth(sut, 150);
            PresentationAlbumArtLoader.SetSourcePath(sut, audioPath);

            bool loadedInitial = PumpDispatcherUntil(
                () => sut.Source is BitmapImage bmp && bmp.PixelWidth == 150,
                timeoutMs: 3000);
            Assert.True(loadedInitial);
            widthBefore = ((BitmapImage)sut.Source).PixelWidth;

            PresentationAlbumArtLoader.SetDecodePixelWidth(sut, 300);
            bool loadedUpgraded = PumpDispatcherUntil(
                () => sut.Source is BitmapImage bmp && bmp.PixelWidth == 300,
                timeoutMs: 3000);
            Assert.True(loadedUpgraded);
            widthAfter = ((BitmapImage)sut.Source).PixelWidth;
        });

        // Assert
        Assert.Equal(150, widthBefore);
        Assert.Equal(300, widthAfter);
    }

    /// <summary>
    /// サムネイルディスクキャッシュの JPEG 品質が高画質基準（90以上）に設定されていることを検証します。
    /// </summary>
    [Fact]
    public void ThumbnailJpegQuality_画質改善基準の90以上であること()
    {
        // Assert
        Assert.InRange(PresentationAlbumArtLoader.ThumbnailJpegQuality, 90, 95);
    }

    private static void RunInStaThread(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
            finally
            {
                dispatcher.InvokeShutdown();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured is not null)
        {
            throw new Xunit.Sdk.XunitException($"STA スレッド内で例外が発生しました: {captured}");
        }
    }

    private static bool PumpDispatcherUntil(Func<bool> condition, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(
                DispatcherPriority.Background,
                new DispatcherOperationCallback(_ =>
                {
                    frame.Continue = false;
                    return null;
                }),
                null);
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }

        return condition();
    }
}
