using System;
using System.IO;
using System.Runtime.InteropServices;
using AudioEffector.Presentation.ViewModels;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="TabBackgroundImageLoader"/> の画像読み込み、キャッシュ、および WIC 例外（COMException を含む）の安全フォールバックを検証するテストクラス
/// </summary>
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
}
