using System.IO;
using System.Threading;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using Moq;
using Xunit;

namespace AudioEffector.Application.Tests.ApplicationServices;

/// <summary>
/// <see cref="DeviceTransferOptionsHelper"/> の転送設定解決と例外時フォールバックを検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class DeviceTransferOptionsHelperTests
{
    /// <summary>
    /// 有効な設定サービスが注入されている場合、設定値に応じた変換・LRC 同梱オプションを返すことを検証します。
    /// </summary>
    [Fact]
    public void ResolveTransferOptions_設定有効時_設定値通りのオプションを返すこと()
    {
        // Arrange
        var mockSettings = new Mock<ISettingsService>();
        mockSettings.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            AppSettings.Default.WithDeviceTransfer(t => t
                .WithConvertMp4ToM4a(true)
                .WithConvertFlacToMp3(true)
                .WithTransferManualLrcFiles(true)
                .WithTransferTextAlignedLrcFiles(true)
                .WithTransferTranscribedLrcFiles(false)));

        // Act
        var transcode = DeviceTransferOptionsHelper.GetTranscodeOptions(mockSettings.Object);
        var lrc = DeviceTransferOptionsHelper.GetLrcTransferOptions(mockSettings.Object);

        // Assert
        Assert.True(transcode.ConvertMp4ToM4a);
        Assert.True(transcode.ConvertFlacToMp3);
        Assert.True(lrc.TransferManualLrcFiles);
        Assert.True(lrc.TransferTextAlignedLrcFiles);
        Assert.False(lrc.TransferTranscribedLrcFiles);
    }

    /// <summary>
    /// 設定読み込み時に例外が発生した場合でも安全な既定値へフォールバックすることを検証します。
    /// </summary>
    [Fact]
    public void ResolveTransferOptions_設定読込例外時_既定オプションへフォールバックすること()
    {
        // Arrange
        var mockSettings = new Mock<ISettingsService>();
        mockSettings.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("read error"));

        // Act
        var (transcode, lrc) = DeviceTransferOptionsHelper.ResolveTransferOptions(mockSettings.Object);

        // Assert
        Assert.False(transcode.ConvertMp4ToM4a);
        Assert.False(transcode.ConvertFlacToMp3);
        Assert.False(lrc.TransferManualLrcFiles);
        Assert.False(lrc.TransferTextAlignedLrcFiles);
        Assert.False(lrc.TransferTranscribedLrcFiles);
    }
}
