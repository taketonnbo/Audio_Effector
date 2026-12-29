using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AudioEffector.Presentation.ViewModels;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="TabBackgroundImageLoader"/> の画像読み込み、キャッシュ、および WIC 例外（COMException を含む）の安全フォールバックを検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class TabBackgroundImageLoaderTests
{
    /// <summary>
    /// WIC デコード失敗時に送出される COMException や I/O 例外が安全フォールバック対象として捕捉判定されることを検証します。
    /// </summary>
    [Fact]
    public void IsHandledLoadException_COMExceptionおよびIO例外指定時_捕捉対象としてTrueを返すこと()
    {
        // Arrange（WINCODEC_ERR_COMPONENTNOTFOUND = 0x88982F50 を Marshal 経由で COMException として生成）
        Exception? comException = Marshal.GetExceptionForHR(unchecked((int)0x88982F50));
        var ioException = new IOException("Read failure");
        var fileFormatException = new FileFormatException("Invalid image");
        var unhandledException = new TimeoutException("Unexpected timeout");

        // Act & Assert
        Assert.IsType<COMException>(comException);
        Assert.True(TabBackgroundImageLoader.IsHandledLoadException(comException!));
        Assert.True(TabBackgroundImageLoader.IsHandledLoadException(ioException));
        Assert.True(TabBackgroundImageLoader.IsHandledLoadException(fileFormatException));
        Assert.False(TabBackgroundImageLoader.IsHandledLoadException(unhandledException));
    }

    /// <summary>
    /// 破損した WebP ヘッダファイルや存在しないファイルを読み込んだ場合、例外を送出せず安全に null を返すことを検証します。
    /// </summary>
    [Fact]
    public void LoadImage_破損WebPファイルおよび不存在ファイル指定時_例外を投げずNullを返すこと()
    {
        // Arrange
        var sut = new TabBackgroundImageLoader();
        string brokenWebpPath = Path.Combine(Path.GetTempPath(), $"ae_broken_{Guid.NewGuid():N}.webp");
        string missingPath = Path.Combine(Path.GetTempPath(), $"ae_missing_{Guid.NewGuid():N}.webp");
        File.WriteAllBytes(brokenWebpPath, [0x52, 0x49, 0x46, 0x46, 0x10, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50, 0x00, 0x00, 0x00, 0x00]);

        try
        {
            // Act
            var brokenResult = sut.LoadImage(brokenWebpPath);
            var missingResult = sut.LoadImage(missingPath);

            // Assert
            Assert.Null(brokenResult);
            Assert.Null(missingResult);
        }
        finally
        {
            if (File.Exists(brokenWebpPath))
            {
                File.Delete(brokenWebpPath);
            }
        }
    }

    /// <summary>
    /// 有効な PNG 画像を連続読み込みした場合、Freeze 済み画像が返り同一インスタンスがキャッシュ再利用されることを検証します。
    /// </summary>
    [Fact]
    public void LoadImage_有効PNG画像の連続読み込み時_Freeze済み画像がキャッシュ再利用されること()
    {
        // Arrange
        var sut = new TabBackgroundImageLoader();
        string validPngPath = Path.Combine(Path.GetTempPath(), $"ae_valid_{Guid.NewGuid():N}.png");
        File.WriteAllBytes(
            validPngPath,
            Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));

        try
        {
            // Act
            var first = sut.LoadImage(validPngPath, TabBackgroundImageLoader.DefaultPreviewDecodePixelWidth);
            var second = sut.LoadImage(validPngPath, TabBackgroundImageLoader.DefaultPreviewDecodePixelWidth);

            // Assert
            Assert.NotNull(first);
            Assert.True(first!.IsFrozen);
            Assert.Same(first, second);
        }
        finally
        {
            if (File.Exists(validPngPath))
            {
                File.Delete(validPngPath);
            }
        }
    }

    /// <summary>
    /// ぼかし半径を指定してカスタム画像を読み込んだ場合、縮小オフスクリーン事前ブラー済みの Freeze 画像が返り、
    /// 同一条件の再要求でファイル I/O なしのキャッシュヒットおよび再利用が行われることを検証します。
    /// </summary>
    [Fact]
    public void LoadImage_ぼかし半径指定時_事前ブラー済みFreeze画像が返りキャッシュ再利用されること()
    {
        // Arrange
        var sut = new TabBackgroundImageLoader();
        string imagePath = Path.Combine(Path.GetTempPath(), $"ae_blur_{Guid.NewGuid():N}.png");
        CreateCheckeredPngFile(imagePath, width: 64, height: 64);

        try
        {
            // Act
            var unblurred = sut.LoadImage(imagePath, TabBackgroundImageLoader.DefaultMainDecodePixelWidth, blurRadius: 0.0);
            var blurredFirst = sut.LoadImage(imagePath, TabBackgroundImageLoader.DefaultMainDecodePixelWidth, blurRadius: 20.0);
            var blurredSecond = sut.LoadImage(imagePath, TabBackgroundImageLoader.DefaultMainDecodePixelWidth, blurRadius: 20.2);
            bool hitUnblurred = sut.TryGetCachedImage(imagePath, TabBackgroundImageLoader.DefaultMainDecodePixelWidth, 0.0, out var cachedUnblurred);
            bool hitBlurred = sut.TryGetCachedImage(imagePath, TabBackgroundImageLoader.DefaultMainDecodePixelWidth, 20.0, out var cachedBlurred);

            // Assert
            Assert.NotNull(unblurred);
            Assert.NotNull(blurredFirst);
            Assert.True(unblurred!.IsFrozen);
            Assert.True(blurredFirst!.IsFrozen);
            Assert.NotSame(unblurred, blurredFirst);
            Assert.Same(blurredFirst, blurredSecond);
            Assert.True(hitUnblurred);
            Assert.Same(unblurred, cachedUnblurred);
            Assert.True(hitBlurred);
            Assert.Same(blurredFirst, cachedBlurred);
        }
        finally
        {
            if (File.Exists(imagePath))
            {
                File.Delete(imagePath);
            }
        }
    }

    /// <summary>
    /// 非同期読み込み（LoadImageAsync）がバックグラウンドで事前ブラー済み Freeze 画像を生成し、2 回目以降はキャッシュヒットすることを検証します。
    /// </summary>
    [Fact]
    public async Task LoadImageAsync_有効画像指定時_非同期でFreeze済み画像が返りキャッシュヒットすること()
    {
        // Arrange
        var sut = new TabBackgroundImageLoader();
        string imagePath = Path.Combine(Path.GetTempPath(), $"ae_async_{Guid.NewGuid():N}.png");
        CreateCheckeredPngFile(imagePath, width: 32, height: 32);

        try
        {
            // Act
            var first = await sut.LoadImageAsync(imagePath, TabBackgroundImageLoader.DefaultMainDecodePixelWidth, blurRadius: 15.0);
            var second = await sut.LoadImageAsync(imagePath, TabBackgroundImageLoader.DefaultMainDecodePixelWidth, blurRadius: 15.0);

            // Assert
            Assert.NotNull(first);
            Assert.True(first!.IsFrozen);
            Assert.Same(first, second);
        }
        finally
        {
            if (File.Exists(imagePath))
            {
                File.Delete(imagePath);
            }
        }
    }

    /// <summary>
    /// アルバムアート等の ImageSource に対してぼかし半径 0 は元画像を返し、ぼかし半径正の場合は事前ブラー済み Freeze 画像を生成・キャッシュ再利用することを検証します。
    /// </summary>
    [Fact]
    public async Task CreateBlurredSource_アルバムアートImageSource指定時_ぼかし有無に応じて元画像または事前ブラー済みFreeze画像をキャッシュ再利用すること()
    {
        // Arrange
        var sut = new TabBackgroundImageLoader();
        var source = CreateCheckeredBitmapSource(width: 64, height: 64);

        // Act
        var unblurred = sut.CreateBlurredSource(source, blurRadius: 0.0);
        var blurredFirst = sut.CreateBlurredSource(source, blurRadius: 18.0);
        var blurredSecond = await sut.CreateBlurredSourceAsync(source, blurRadius: 18.0);
        bool hitCached = sut.TryGetCachedBlurredSource(source, blurRadius: 18.0, out var cached);

        // Assert
        Assert.Same(source, unblurred);
        Assert.NotNull(blurredFirst);
        Assert.True(blurredFirst!.IsFrozen);
        Assert.NotSame(source, blurredFirst);
        Assert.Same(blurredFirst, blurredSecond);
        Assert.True(hitCached);
        Assert.Same(blurredFirst, cached);
    }

    /// <summary>
    /// 縦長のカスタム画像に対してぼかし半径を指定して読み込んだ場合、
    /// 長辺（PixelWidth / PixelHeight の両方）が DefaultBlurDecodePixelWidth 以下へ縮小された Freeze 済み画像が返ることを検証します。
    /// </summary>
    [Fact]
    public void LoadImage_縦長カスタム画像でぼかし半径指定時_長辺がDefaultBlurDecodePixelWidth以下へ縮小されること()
    {
        // Arrange
        var sut = new TabBackgroundImageLoader();
        string portraitPath = Path.Combine(Path.GetTempPath(), $"ae_portrait_{Guid.NewGuid():N}.png");
        CreateCheckeredPngFile(portraitPath, width: 200, height: 800);

        try
        {
            // Act
            var result = sut.LoadImage(portraitPath, TabBackgroundImageLoader.DefaultMainDecodePixelWidth, blurRadius: 20.0);

            // Assert
            var bitmap = Assert.IsAssignableFrom<BitmapSource>(result);
            Assert.True(bitmap.IsFrozen);
            Assert.True(bitmap.PixelWidth <= TabBackgroundImageLoader.DefaultBlurDecodePixelWidth);
            Assert.True(bitmap.PixelHeight <= TabBackgroundImageLoader.DefaultBlurDecodePixelWidth);
            Assert.Equal(TabBackgroundImageLoader.DefaultBlurDecodePixelWidth, bitmap.PixelHeight);
            Assert.Equal(90, bitmap.PixelWidth);
        }
        finally
        {
            if (File.Exists(portraitPath))
            {
                File.Delete(portraitPath);
            }
        }
    }

    private static BitmapSource CreateCheckeredBitmapSource(int width, int height)
    {
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                bool isLight = ((x / 8) + (y / 8)) % 2 == 0;
                int idx = (y * stride) + (x * 4);
                pixels[idx] = isLight ? (byte)240 : (byte)20;
                pixels[idx + 1] = isLight ? (byte)200 : (byte)40;
                pixels[idx + 2] = isLight ? (byte)60 : (byte)220;
                pixels[idx + 3] = 255;
            }
        }

        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bitmap.Freeze();
        return bitmap;
    }

    private static void CreateCheckeredPngFile(string path, int width, int height)
    {
        var bitmap = CreateCheckeredBitmapSource(width, height);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        encoder.Save(fs);
    }
}
