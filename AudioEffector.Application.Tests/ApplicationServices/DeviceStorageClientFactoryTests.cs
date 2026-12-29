using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using Moq;
using Xunit;

namespace AudioEffector.Application.Tests.ApplicationServices;

/// <summary>
/// <see cref="DeviceStorageClientFactory"/> のクライアント生成およびゲートウェイ優先解決を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class DeviceStorageClientFactoryTests
{
    /// <summary>
    /// ゲートウェイがクライアントを返す場合はそれを優先し、未設定かつ FileSystem 種別の場合は既定のローカルクライアントを返すことを検証します。
    /// </summary>
    [Fact]
    public void CreateClient_ゲートウェイ有無とデバイス種別指定時_期待されるクライアントを返すこと()
    {
        // Arrange
        var fsDescriptor = new ConnectedDeviceDescriptor("FS:E", "USB (E:\\)", ConnectedDeviceKind.FileSystem, @"E:\");
        var mtpDescriptor = new ConnectedDeviceDescriptor("MTP:WALKMAN", "WALKMAN", ConnectedDeviceKind.Mtp, @"\");

        var mockGatewayClient = new Mock<IDeviceStorageClient>();
        var mockGateway = new Mock<IDeviceStorageGateway>();
        mockGateway.Setup(g => g.CreateClient(mtpDescriptor)).Returns(mockGatewayClient.Object);

        var sutWithGateway = new DeviceStorageClientFactory(mockGateway.Object);
        var sutWithoutGateway = new DeviceStorageClientFactory();

        // Act
        var mtpClient = sutWithGateway.CreateClient(mtpDescriptor);
        var mtpFallback = sutWithoutGateway.CreateClient(mtpDescriptor);
        var fsFallback = sutWithoutGateway.CreateClient(fsDescriptor);

        // Assert
        Assert.Same(mockGatewayClient.Object, mtpClient);
        Assert.Null(mtpFallback);
        Assert.NotNull(fsFallback);
        Assert.Equal(ConnectedDeviceKind.FileSystem, fsFallback!.Kind);
    }
}
