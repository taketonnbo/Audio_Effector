using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Infrastructure.DataTransfer;
using AudioEffector.Infrastructure.IO;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.DataTransfer;

/// <summary>
/// <see cref="PortableDeviceStorageGateway"/> およびファイルシステム用 <see cref="IDeviceStorageClient"/> の
/// クライアント解決・アップロード／ダウンロード・既存ファイル保護・キャンセル時後始末・切断検知を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class PortableDeviceStorageGatewayTests
{
    /// <summary>
    /// CreateClient が FileSystem 記述子に対して FileSystem クライアントを返し、NativeHandle 未設定の MTP 記述子に対して null を返すことを検証します。
    /// </summary>
    [Fact]
    public void CreateClient_FileSystem記述子とHandle未設定MTP記述子_期待されるクライアント解決結果を返すこと()
    {
        // Arrange
        var sut = new PortableDeviceStorageGateway(LocalFileSystemService.Instance);
        var fsDescriptor = new ConnectedDeviceDescriptor("FS:USB|E:\\", "USB (E:\\)", ConnectedDeviceKind.FileSystem, @"E:\");
        var mtpWithoutHandle = new ConnectedDeviceDescriptor("MTP:WALKMAN", "WALKMAN", ConnectedDeviceKind.Mtp, @"\", nativeHandle: null);

        // Act
        var fsClient = sut.CreateClient(fsDescriptor);
        var mtpClient = sut.CreateClient(mtpWithoutHandle);

        // Assert
        Assert.NotNull(fsClient);
        Assert.Equal(ConnectedDeviceKind.FileSystem, fsClient!.Kind);
        Assert.True(fsClient.IsConnected);
        Assert.Null(mtpClient);
    }

    /// <summary>
    /// FileSystem クライアントの UploadFileAsync が正常にファイルをコピーでき、ディレクトリ作成・列挙・削除が機能することを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Fact]
    public async Task FileSystemClient_UploadFileAsyncおよびディレクトリ操作_正常に転送と削除が行えること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_GatewayUpload_{Guid.NewGuid():N}");
        string srcDir = Path.Combine(tempRoot, "src");
        string destDir = Path.Combine(tempRoot, "dest", "Artist", "Album");
        Directory.CreateDirectory(srcDir);
        string srcFile = Path.Combine(srcDir, "01_Track.mp3");
        byte[] expectedBytes = Enumerable.Range(0, 128).Select(i => (byte)i).ToArray();
        await File.WriteAllBytesAsync(srcFile, expectedBytes);

        try
        {
            var sut = new PortableDeviceStorageGateway(LocalFileSystemService.Instance);
            var client = sut.CreateClient(new ConnectedDeviceDescriptor("FS:TEST", "TEST", ConnectedDeviceKind.FileSystem, tempRoot))!;
            string destFile = Path.Combine(destDir, "01_Track.mp3");

            // Act
            client.CreateDirectory(destDir);
            await client.UploadFileAsync(srcFile, destFile);

            // Assert
            Assert.True(client.DirectoryExists(destDir));
            Assert.True(client.FileExists(destFile));
            Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(destFile));
            Assert.Contains(destFile, client.GetFiles(destDir));

            client.DeleteFile(destFile);
            Assert.False(client.FileExists(destFile));

            client.DeleteDirectory(destDir, recursive: true);
            Assert.False(client.DirectoryExists(destDir));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// FileSystem クライアントの UploadFileAsync が途中キャンセルされた場合、不完全な転送先ファイルが残らないことを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Fact]
    public async Task FileSystemClient_UploadFileAsync途中キャンセル時_不完全ファイルが削除されること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_GatewayCancelUp_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        string srcFile = Path.Combine(tempRoot, "source.bin");
        string destFile = Path.Combine(tempRoot, "dest.bin");
        await File.WriteAllBytesAsync(srcFile, new byte[256 * 1024]);

        try
        {
            var sut = new PortableDeviceStorageGateway(LocalFileSystemService.Instance);
            var client = sut.CreateClient(new ConnectedDeviceDescriptor("FS:TEST", "TEST", ConnectedDeviceKind.FileSystem, tempRoot))!;
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            // Act & Assert
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.UploadFileAsync(srcFile, destFile, cts.Token));
            Assert.False(File.Exists(destFile));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// FileSystem クライアントの DownloadFileAsync が正常ダウンロードでき、同名既存ファイル存在時は上書き・誤削除せず保護することを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Fact]
    public async Task FileSystemClient_DownloadFileAsync_正常ダウンロードと既存ファイル保護が行われること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_GatewayDl_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        string deviceFile = Path.Combine(tempRoot, "device_song.mp3");
        string newLocalFile = Path.Combine(tempRoot, "new_local.mp3");
        string existingLocalFile = Path.Combine(tempRoot, "existing_local.mp3");
        await File.WriteAllTextAsync(deviceFile, "device-audio-content");
        await File.WriteAllTextAsync(existingLocalFile, "keep-existing-content");

        try
        {
            var sut = new PortableDeviceStorageGateway(LocalFileSystemService.Instance);
            var client = sut.CreateClient(new ConnectedDeviceDescriptor("FS:TEST", "TEST", ConnectedDeviceKind.FileSystem, tempRoot))!;

            // Act: 新規ダウンロード
            await client.DownloadFileAsync(deviceFile, newLocalFile);

            // Assert: 新規ダウンロード成功
            Assert.True(File.Exists(newLocalFile));
            Assert.Equal("device-audio-content", await File.ReadAllTextAsync(newLocalFile));

            // Act & Assert: 既存ファイルは FileMode.CreateNew により保護され内容も維持される
            await Assert.ThrowsAsync<IOException>(() => client.DownloadFileAsync(deviceFile, existingLocalFile));
            Assert.True(File.Exists(existingLocalFile));
            Assert.Equal("keep-existing-content", await File.ReadAllTextAsync(existingLocalFile));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// FileSystem クライアントの DownloadFileAsync が途中キャンセルされた場合、新規作成された不完全ファイルのみ削除されることを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Fact]
    public async Task FileSystemClient_DownloadFileAsync途中キャンセル時_不完全ファイルが削除されること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_GatewayCancelDl_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        string deviceFile = Path.Combine(tempRoot, "device_large.bin");
        string destFile = Path.Combine(tempRoot, "local_incomplete.bin");
        await File.WriteAllBytesAsync(deviceFile, new byte[256 * 1024]);

        try
        {
            var sut = new PortableDeviceStorageGateway(LocalFileSystemService.Instance);
            var client = sut.CreateClient(new ConnectedDeviceDescriptor("FS:TEST", "TEST", ConnectedDeviceKind.FileSystem, tempRoot))!;
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            // Act & Assert
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.DownloadFileAsync(deviceFile, destFile, cts.Token));
            Assert.False(File.Exists(destFile));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// FileSystem クライアントの IsFatalTransferException がドライブ消失・ルート不在時に true、通常例外かつルート存在時に false を返すことを検証します。
    /// </summary>
    [Fact]
    public void FileSystemClient_IsFatalTransferException_切断条件のみTrueを返すこと()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_GatewayFatal_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        string missingRoot = Path.Combine(tempRoot, "nonexistent");

        try
        {
            var sut = new PortableDeviceStorageGateway(LocalFileSystemService.Instance);
            var client = sut.CreateClient(new ConnectedDeviceDescriptor("FS:TEST", "TEST", ConnectedDeviceKind.FileSystem, tempRoot))!;

            // Act & Assert
            Assert.True(client.IsFatalTransferException(tempRoot, new DriveNotFoundException("Drive lost")));
            Assert.True(client.IsFatalTransferException(missingRoot, new IOException("Path missing")));
            Assert.False(client.IsFatalTransferException(tempRoot, new IOException("Single file locked")));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// MTP クライアントの IsFatalTransferException 判定が Media Foundation 起因の COMException（0xC00Dxxxx、直接およびネスト）を除外し、
    /// MTP 通信切断系例外および未接続時のみ true を返すことを検証します。
    /// </summary>
    [Fact]
    public void MtpClient_IsFatalTransferException_MediaFoundation起因COMExceptionを除外し切断系のみTrueを返すこと()
    {
        // Arrange
        var mfDirect = (Exception)Activator.CreateInstance(
            typeof(System.Runtime.InteropServices.COMException),
            "MF_E_UNSUPPORTED_BYTESTREAM_TYPE",
            unchecked((int)0xC00D36B4))!;
        var mfWrapped = new InvalidOperationException("Transcode failed", mfDirect);
        var mfAggregate = new AggregateException("Batch error", mfDirect);

        var mtpDisconnectDirect = (Exception)Activator.CreateInstance(
            typeof(System.Runtime.InteropServices.COMException),
            "WPD_E_DEVICE_NOT_CONNECTED",
            unchecked((int)0x8007048F))!;
        var mtpDisconnectWrapped = new InvalidOperationException("MTP write failed", mtpDisconnectDirect);
        var win32DisconnectIo = new IOException("Device disconnected", unchecked((int)0x8007048F));
        var regularIo = new IOException("Single file I/O error");

        // Act & Assert: 接続中は Media Foundation 起因の COMException（直接・ネスト）や通常 I/O 例外を致命的扱いしない
        Assert.False(PortableDeviceStorageGateway.IsMtpFatalTransferException(isConnected: true, mfDirect));
        Assert.False(PortableDeviceStorageGateway.IsMtpFatalTransferException(isConnected: true, mfWrapped));
        Assert.False(PortableDeviceStorageGateway.IsMtpFatalTransferException(isConnected: true, mfAggregate));
        Assert.False(PortableDeviceStorageGateway.IsMtpFatalTransferException(isConnected: true, regularIo));

        // Act & Assert: 接続中でも MTP 切断系 COMException / Win32 切断 IOException は致命的扱い
        Assert.True(PortableDeviceStorageGateway.IsMtpFatalTransferException(isConnected: true, mtpDisconnectDirect));
        Assert.True(PortableDeviceStorageGateway.IsMtpFatalTransferException(isConnected: true, mtpDisconnectWrapped));
        Assert.True(PortableDeviceStorageGateway.IsMtpFatalTransferException(isConnected: true, win32DisconnectIo));

        // Act & Assert: 未接続時は Media Foundation 起因例外であっても致命的扱い
        Assert.True(PortableDeviceStorageGateway.IsMtpFatalTransferException(isConnected: false, mfDirect));
        Assert.Throws<ArgumentNullException>(() => PortableDeviceStorageGateway.IsMtpFatalTransferException(isConnected: true, null!));
    }
}
