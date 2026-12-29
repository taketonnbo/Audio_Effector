using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using AudioEffector.Application.Common;
using Xunit;

namespace AudioEffector.Application.Tests.Common;

/// <summary>
/// <see cref="DeviceTransferErrorMessageResolver"/> の MTP / USB ストレージ例外分類・日本語メッセージ変換を検証する単体テスト
/// </summary>
[Trait("Category", "Unit")]
public sealed class DeviceTransferErrorMessageResolverTests
{
    private const int HRESULT_DISK_FULL = unchecked((int)0x80070070);
    private const int HRESULT_SHARING_VIOLATION = unchecked((int)0x80070020);
    private const int HRESULT_DEVICE_NOT_READY = unchecked((int)0x80070015);
    private const int HRESULT_DEVICE_NOT_CONNECTED = unchecked((int)0x8007048F);

    /// <summary>
    /// MTP の COMException が通信切断・ロック解除案内の日本語メッセージへ変換され、生英語や COM エラーが露出しないことを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_COMException_MTP通信切断の日本語メッセージを返し生英語を含まないこと()
    {
        // Arrange
        var ex = (Exception)Activator.CreateInstance(
            typeof(COMException),
            "WPD_E_DEVICE_NOT_CONNECTED (0x8007048F)",
            HRESULT_DEVICE_NOT_CONNECTED)!;

        // Act
        string result = DeviceTransferErrorMessageResolver.ResolveErrorMessage(ex, "デバイスへの接続に失敗しました", isMtpDevice: true);

        // Assert
        Assert.True(DeviceTransferErrorMessageResolver.IsDeviceDisconnectionException(ex));
        Assert.Contains("デバイスへの接続に失敗しました。", result);
        Assert.Contains(DeviceTransferErrorMessageResolver.MTP_DISCONNECTED_MESSAGE, result);
        Assert.DoesNotContain("WPD_E_DEVICE_NOT_CONNECTED", result);
        Assert.DoesNotContain("0x8007048F", result);
    }

    /// <summary>
    /// 切断系 HResult を持つ IOException が対象機器種別に応じた日本語切断メッセージへ変換されることを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_切断系IOException_機器種別に応じた日本語切断メッセージを返すこと()
    {
        // Arrange
        var ex = new IOException("The device is not ready.", HRESULT_DEVICE_NOT_READY);

        // Act
        string usbResult = DeviceTransferErrorMessageResolver.ResolveErrorMessage(ex, isMtpDevice: false);
        string mtpResult = DeviceTransferErrorMessageResolver.ResolveErrorMessage(ex, isMtpDevice: true);

        // Assert
        Assert.True(DeviceTransferErrorMessageResolver.IsDeviceDisconnectionException(ex));
        Assert.Equal(DeviceTransferErrorMessageResolver.DEVICE_NOT_FOUND_MESSAGE, usbResult);
        Assert.Equal(DeviceTransferErrorMessageResolver.MTP_DISCONNECTED_MESSAGE, mtpResult);
        Assert.DoesNotContain("device is not ready", usbResult);
    }

    /// <summary>
    /// ディスク容量不足の IOException が空き容量確保案内の日本語メッセージへ変換されることを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_IOException容量不足_空き容量不足の日本語メッセージを返すこと()
    {
        // Arrange
        var ex = new IOException("There is not enough space on the disk.", HRESULT_DISK_FULL);

        // Act
        string result = DeviceTransferErrorMessageResolver.ResolveErrorMessage(ex);

        // Assert
        Assert.Equal(DeviceTransferErrorMessageResolver.DISK_FULL_MESSAGE, result);
        Assert.DoesNotContain("not enough space", result);
    }

    /// <summary>
    /// UnauthorizedAccessException・SecurityException・共有違反 IOException がアクセス拒否・書き込み保護案内の日本語メッセージへ変換されることを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_権限不足および共有違反_アクセス拒否の日本語メッセージを返すこと()
    {
        // Arrange
        var unauthorized = new UnauthorizedAccessException("Access to the path 'E:\\Music\\01.mp3' is denied.");
        var security = new SecurityException("Security error.");
        var sharing = new IOException("The process cannot access the file.", HRESULT_SHARING_VIOLATION);

        // Act
        string r1 = DeviceTransferErrorMessageResolver.ResolveErrorMessage(unauthorized);
        string r2 = DeviceTransferErrorMessageResolver.ResolveErrorMessage(security);
        string r3 = DeviceTransferErrorMessageResolver.ResolveErrorMessage(sharing);

        // Assert
        Assert.Equal(DeviceTransferErrorMessageResolver.ACCESS_DENIED_MESSAGE, r1);
        Assert.Equal(DeviceTransferErrorMessageResolver.ACCESS_DENIED_MESSAGE, r2);
        Assert.Equal(DeviceTransferErrorMessageResolver.ACCESS_DENIED_MESSAGE, r3);
        Assert.DoesNotContain("Access to the path", r1);
    }

    /// <summary>
    /// DriveNotFoundException および DirectoryNotFoundException がドライブ・フォルダ接続確認案内の日本語メッセージへ変換されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(typeof(DriveNotFoundException), "Could not find the drive 'E:\\'.")]
    [InlineData(typeof(DirectoryNotFoundException), "Could not find a part of the path 'E:\\Music'.")]
    public void ResolveErrorMessage_ドライブまたはディレクトリ未検出_接続確認案内の日本語メッセージを返すこと(Type exceptionType, string rawMessage)
    {
        // Arrange
        var ex = (Exception)Activator.CreateInstance(exceptionType, rawMessage)!;

        // Act
        string result = DeviceTransferErrorMessageResolver.ResolveErrorMessage(ex);

        // Assert
        Assert.Equal(DeviceTransferErrorMessageResolver.DEVICE_NOT_FOUND_MESSAGE, result);
        Assert.DoesNotContain("Could not find", result);
    }

    /// <summary>
    /// 英語の音声変換失敗例外がフォーマット変換失敗の日本語メッセージへ変換され、安全な日本語デコードエラーは保持されることを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_音声変換失敗例外_英語は日本語へ変換し安全な日本語メッセージは保持すること()
    {
        // Arrange
        var rawFfmpegEx = new InvalidOperationException("FFmpeg exited with code 1: invalid stream");
        var rawInvalidDataEx = new InvalidDataException("Invalid FLAC frame header.");
        var safeJapaneseEx = new InvalidDataException("FLAC デコードに失敗しました");

        // Act
        string r1 = DeviceTransferErrorMessageResolver.ResolveErrorMessage(rawFfmpegEx);
        string r2 = DeviceTransferErrorMessageResolver.ResolveErrorMessage(rawInvalidDataEx);
        string r3 = DeviceTransferErrorMessageResolver.ResolveErrorMessage(safeJapaneseEx);

        // Assert
        Assert.Equal(DeviceTransferErrorMessageResolver.TRANSCODE_FAILED_MESSAGE, r1);
        Assert.Equal(DeviceTransferErrorMessageResolver.TRANSCODE_FAILED_MESSAGE, r2);
        Assert.Equal("FLAC デコードに失敗しました", r3);
        Assert.DoesNotContain("FFmpeg", r1);
        Assert.DoesNotContain("Invalid FLAC", r2);
    }

    /// <summary>
    /// 分類不能な英語例外が既定フォールバック日本語メッセージへ変換され生英語を露出しないことを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_汎用英語例外_既定フォールバックへ変換され生英語を含まないこと()
    {
        // Arrange
        var ex = new InvalidOperationException("Unexpected native transport failure");

        // Act
        string result = DeviceTransferErrorMessageResolver.ResolveErrorMessage(ex);

        // Assert
        Assert.Equal(DeviceTransferErrorMessageResolver.DEFAULT_DEVICE_ERROR_MESSAGE, result);
        Assert.DoesNotContain("Unexpected native", result);
    }

    /// <summary>
    /// Media Foundation 起因の COMException（0xC00Dxxxx）が MTP 通信切断ではなく音声変換失敗として分類されることを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_MediaFoundationCOMException_音声変換失敗として分類され切断扱いにならないこと()
    {
        // Arrange
        var mfComEx = (Exception)Activator.CreateInstance(
            typeof(COMException),
            "MF_E_INVALIDMEDIATYPE (0xC00D36B4)",
            unchecked((int)0xC00D36B4))!;

        // Act
        bool isDisconnected = DeviceTransferErrorMessageResolver.IsDeviceDisconnectionException(mfComEx);
        string result = DeviceTransferErrorMessageResolver.ResolveErrorMessage(mfComEx, isMtpDevice: false);

        // Assert
        Assert.False(isDisconnected);
        Assert.Equal(DeviceTransferErrorMessageResolver.TRANSCODE_FAILED_MESSAGE, result);
        Assert.DoesNotContain("MF_E_INVALIDMEDIATYPE", result);
    }

    /// <summary>
    /// 内側例外としてラップされた InvalidDataException や ArgumentNullException / ArgumentOutOfRangeException が適切に分類されることを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_ネストされたInvalidDataおよびArgumentNull系例外_適切に分類されること()
    {
        // Arrange
        var wrappedInvalidData = new InvalidOperationException("wrapper", new InvalidDataException("Corrupt stream header"));
        var argNullEx = new ArgumentNullException("target", "Value cannot be null.");
        var argRangeEx = new ArgumentOutOfRangeException("index", "Index was out of range.");

        // Act
        string nestedResult = DeviceTransferErrorMessageResolver.ResolveErrorMessage(wrappedInvalidData);
        string nullResult = DeviceTransferErrorMessageResolver.ResolveErrorMessage(argNullEx);
        string rangeResult = DeviceTransferErrorMessageResolver.ResolveErrorMessage(argRangeEx);

        // Assert
        Assert.Equal(DeviceTransferErrorMessageResolver.TRANSCODE_FAILED_MESSAGE, nestedResult);
        Assert.Equal(DeviceTransferErrorMessageResolver.DEFAULT_DEVICE_ERROR_MESSAGE, nullResult);
        Assert.Equal(DeviceTransferErrorMessageResolver.DEFAULT_DEVICE_ERROR_MESSAGE, rangeResult);
        Assert.DoesNotContain("Value cannot be null", nullResult);
    }

    /// <summary>
    /// 致命的中断メッセージが生の英語例外文字列を含まず、機器種別と転送方向に応じた日本語メッセージを返すことを検証します。
    /// </summary>
    [Fact]
    public void ResolveFatalAbortMessage_MTPおよびUSB切断時_生英語を含まない日本語中断メッセージを返すこと()
    {
        // Arrange
        var comEx = (Exception)Activator.CreateInstance(
            typeof(COMException),
            "Raw COM error 0x8007048F",
            HRESULT_DEVICE_NOT_CONNECTED)!;
        var driveEx = new DriveNotFoundException("Could not find the drive 'F:\\'.");

        // Act
        string mtpTransfer = DeviceTransferErrorMessageResolver.ResolveFatalAbortMessage(comEx, isMtpDevice: true, isImport: false);
        string mtpImport = DeviceTransferErrorMessageResolver.ResolveFatalAbortMessage(comEx, isMtpDevice: true, isImport: true);
        string usbTransfer = DeviceTransferErrorMessageResolver.ResolveFatalAbortMessage(driveEx, isMtpDevice: false, isImport: false);
        string usbImport = DeviceTransferErrorMessageResolver.ResolveFatalAbortMessage(driveEx, isMtpDevice: false, isImport: true);

        // Assert
        Assert.Contains("転送を中断しました。", mtpTransfer);
        Assert.Contains("USB ケーブル", mtpTransfer);
        Assert.DoesNotContain("Raw COM error", mtpTransfer);

        Assert.Contains("取り込みを中断しました。", mtpImport);
        Assert.DoesNotContain("Raw COM error", mtpImport);

        Assert.Contains("転送を中断しました。", usbTransfer);
        Assert.Contains("接続状態をご確認", usbTransfer);
        Assert.DoesNotContain("Could not find", usbTransfer);

        Assert.Contains("取り込みを中断しました。", usbImport);
        Assert.DoesNotContain("Could not find", usbImport);
    }
}
