using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 接続デバイス記述情報からストレージ操作クライアント（<see cref="IDeviceStorageClient"/>）を生成するファクトリ
/// </summary>
public sealed class DeviceStorageClientFactory
{
    private readonly IDeviceStorageGateway? _deviceStorageGateway;
    private readonly IFileSystemService _fileSystemService;

    /// <summary>
    /// <see cref="DeviceStorageClientFactory"/> を初期化します
    /// </summary>
    /// <param name="deviceStorageGateway">接続デバイス検出およびストレージクライアント解決ゲートウェイ（任意）</param>
    /// <param name="fileSystemService">ローカルファイルシステム操作サービス（任意）</param>
    public DeviceStorageClientFactory(
        IDeviceStorageGateway? deviceStorageGateway = null,
        IFileSystemService? fileSystemService = null)
    {
        _deviceStorageGateway = deviceStorageGateway;
        _fileSystemService = fileSystemService ?? DefaultFileSystemService.Instance;
    }

    /// <summary>
    /// 指定された接続デバイスに対するストレージ操作クライアントを生成します
    /// </summary>
    /// <param name="device">接続デバイス記述情報</param>
    /// <returns>操作クライアント（解決できない場合は <see langword="null"/>）</returns>
    public IDeviceStorageClient? CreateClient(ConnectedDeviceDescriptor device)
    {
        ArgumentNullException.ThrowIfNull(device);
        var client = _deviceStorageGateway?.CreateClient(device);
        if (client != null)
        {
            return client;
        }

        return device.Kind == ConnectedDeviceKind.FileSystem
            ? new LocalFileSystemDeviceStorageClient(_fileSystemService)
            : null;
    }

    private sealed class LocalFileSystemDeviceStorageClient : IDeviceStorageClient
    {
        private const int COPY_BUFFER_SIZE = 64 * 1024;
        private readonly IFileSystemService _fs;

        public LocalFileSystemDeviceStorageClient(IFileSystemService fs)
        {
            _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        }

        public ConnectedDeviceKind Kind => ConnectedDeviceKind.FileSystem;

        public bool IsConnected => true;

        public void Connect()
        {
        }

        public void Disconnect()
        {
        }

        public bool DirectoryExists(string path) => _fs.DirectoryExists(path);

        public void CreateDirectory(string path) => _fs.CreateDirectory(path);

        public IEnumerable<string> GetDirectories(string path) => _fs.EnumerateDirectories(path);

        public IEnumerable<string> GetFiles(string path) => _fs.EnumerateFiles(path);

        public bool FileExists(string path) => _fs.FileExists(path);

        public void DeleteFile(string path) => _fs.DeleteFile(path);

        public void DeleteDirectory(string path, bool recursive = false) => _fs.DeleteDirectory(path, recursive);

        public async Task UploadFileAsync(string sourceFilePath, string destinationDevicePath, CancellationToken cancellationToken = default)
        {
            await CopyStreamWithCleanupAsync(sourceFilePath, destinationDevicePath, FileMode.Create, cancellationToken).ConfigureAwait(false);
        }

        public async Task DownloadFileAsync(string sourceDevicePath, string destinationLocalPath, CancellationToken cancellationToken = default)
        {
            await CopyStreamWithCleanupAsync(sourceDevicePath, destinationLocalPath, FileMode.CreateNew, cancellationToken).ConfigureAwait(false);
        }

        public DeviceStorageSpace GetStorageSpace(string currentPath) => DeviceStorageSpace.Empty;

        public bool IsFatalTransferException(string rootOrDestinationPath, Exception exception)
            => exception is DriveNotFoundException || !_fs.DirectoryExists(rootOrDestinationPath);

        private async Task CopyStreamWithCleanupAsync(
            string sourcePath,
            string destinationPath,
            FileMode destinationMode,
            CancellationToken cancellationToken)
        {
            var buffer = new byte[COPY_BUFFER_SIZE];
            bool destCreated = false;
            bool completed = false;

            try
            {
                await using var sourceStream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, COPY_BUFFER_SIZE, useAsync: true);
                await using var destStream = new FileStream(destinationPath, destinationMode, FileAccess.Write, FileShare.None, COPY_BUFFER_SIZE, useAsync: true);
                destCreated = true;

                int bytesRead;
                while ((bytesRead = await sourceStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await destStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                }

                await destStream.FlushAsync(cancellationToken).ConfigureAwait(false);
                completed = true;
            }
            finally
            {
                if (!completed && destCreated)
                {
                    try
                    {
                        if (_fs.FileExists(destinationPath))
                        {
                            _fs.DeleteFile(destinationPath);
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"不完全ファイルの削除に失敗しました ({destinationPath}): {ex.Message}");
                    }
                }
            }
        }
    }
}
