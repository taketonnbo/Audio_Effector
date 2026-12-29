using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Infrastructure.IO;
using MediaDevices;

namespace AudioEffector.Infrastructure.DataTransfer;

/// <summary>
/// リムーバブルドライブおよび MTP デバイスの検出・ストレージ操作クライアント生成を行うゲートウェイ実装
/// </summary>
public sealed class PortableDeviceStorageGateway : IDeviceStorageGateway
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private readonly IFileSystemService _fileSystemService;

    /// <summary>
    /// <see cref="PortableDeviceStorageGateway"/> のインスタンスを初期化します
    /// </summary>
    /// <param name="fileSystemService">ローカルファイルシステム操作サービス（任意）</param>
    public PortableDeviceStorageGateway(IFileSystemService? fileSystemService = null)
    {
        _fileSystemService = fileSystemService ?? LocalFileSystemService.Instance;
    }

    /// <inheritdoc />
    public IReadOnlyList<ConnectedDeviceDescriptor> GetConnectedDevices()
    {
        var result = new List<ConnectedDeviceDescriptor>();

        // 1. リムーバブルドライブ（FileSystem）
        try
        {
            var drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable).ToList();
            foreach (var drive in drives)
            {
                string name = drive.IsReady && !string.IsNullOrWhiteSpace(drive.VolumeLabel)
                    ? $"{drive.VolumeLabel} ({drive.Name})"
                    : $"リムーバブルディスク ({drive.Name})";
                string rootPath = drive.RootDirectory.FullName;
                string deviceKey = BuildFileSystemDeviceKey(drive, rootPath, name);
                var storageSpace = ReadFileSystemStorageSpace(drive);
                result.Add(new ConnectedDeviceDescriptor(
                    deviceKey: deviceKey,
                    name: name,
                    kind: ConnectedDeviceKind.FileSystem,
                    rootPath: rootPath,
                    storageSpace: storageSpace,
                    nativeHandle: drive));
            }
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "リムーバブルドライブ一覧の取得に失敗しました。");
        }

        // 2. MTP デバイス
        try
        {
            var devices = MediaDevice.GetDevices();
            foreach (var device in devices)
            {
                string name = device.FriendlyName ?? string.Empty;
                string deviceKey = BuildMtpDeviceKey(device, name);
                result.Add(new ConnectedDeviceDescriptor(
                    deviceKey: deviceKey,
                    name: name,
                    kind: ConnectedDeviceKind.Mtp,
                    rootPath: @"\",
                    storageSpace: DeviceStorageSpace.Empty,
                    nativeHandle: device));
            }
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "MTP デバイス一覧の取得に失敗しました。");
        }

        return result;
    }

    /// <inheritdoc />
    public IDeviceStorageClient? CreateClient(ConnectedDeviceDescriptor device)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (device.Kind == ConnectedDeviceKind.FileSystem)
        {
            return new FileSystemDeviceStorageClient(_fileSystemService, device.NativeHandle as DriveInfo);
        }

        if (device.NativeHandle is MediaDevice mediaDevice)
        {
            return new MtpDeviceStorageClient(mediaDevice, _fileSystemService);
        }

        return null;
    }

    /// <summary>
    /// リムーバブルドライブ用のストレージ操作クライアントを生成します
    /// </summary>
    /// <param name="fileSystemService">ファイルシステム操作サービス</param>
    /// <param name="drive">対象ドライブ情報（任意）</param>
    /// <returns>ファイルシステム用ストレージクライアント</returns>
    public static IDeviceStorageClient CreateFileSystemClient(IFileSystemService fileSystemService, DriveInfo? drive = null)
        => new FileSystemDeviceStorageClient(fileSystemService, drive);

    /// <summary>
    /// 指定された <see cref="MediaDevice"/> 用のストレージ操作クライアントを生成します
    /// </summary>
    /// <param name="mediaDevice">対象 MTP デバイス</param>
    /// <param name="fileSystemService">ローカルファイルシステム操作サービス（任意）</param>
    /// <returns>MTP 用ストレージクライアント</returns>
    public static IDeviceStorageClient CreateMtpClient(MediaDevice mediaDevice, IFileSystemService? fileSystemService = null)
        => new MtpDeviceStorageClient(mediaDevice, fileSystemService ?? LocalFileSystemService.Instance);

    private static string BuildFileSystemDeviceKey(DriveInfo drive, string rootPath, string fallbackName)
    {
        string label = string.Empty;
        string root = rootPath?.Trim() ?? string.Empty;
        try
        {
            root = drive.RootDirectory.FullName;
            if (drive.IsReady && !string.IsNullOrWhiteSpace(drive.VolumeLabel))
            {
                label = drive.VolumeLabel.Trim();
            }
        }
        catch
        {
            // ドライブ未準備時はフォールバック
        }

        if (string.IsNullOrWhiteSpace(root))
        {
            root = fallbackName.Trim();
        }

        if (string.IsNullOrWhiteSpace(root))
        {
            return string.Empty;
        }

        return string.IsNullOrEmpty(label) ? $"FS:{root}" : $"FS:{label}|{root}";
    }

    private static string BuildMtpDeviceKey(MediaDevice device, string fallbackName)
    {
        string? deviceId = null;
        try { deviceId = device.DeviceId; } catch { }
        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            return $"MTP:{deviceId.Trim()}";
        }

        string? friendlyName = null;
        try { friendlyName = device.FriendlyName; } catch { }
        string effectiveName = !string.IsNullOrWhiteSpace(friendlyName) ? friendlyName.Trim() : fallbackName.Trim();
        return string.IsNullOrWhiteSpace(effectiveName) ? string.Empty : $"MTP:{effectiveName}";
    }

    private static DeviceStorageSpace ReadFileSystemStorageSpace(DriveInfo? drive)
    {
        if (drive == null)
        {
            return DeviceStorageSpace.Empty;
        }

        try
        {
            if (drive.IsReady && drive.TotalSize > 0)
            {
                return new DeviceStorageSpace(true, drive.TotalSize, drive.AvailableFreeSpace);
            }
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "ファイルシステムドライブの容量取得に失敗しました。");
        }

        return DeviceStorageSpace.Empty;
    }

    private sealed class FileSystemDeviceStorageClient : IDeviceStorageClient
    {
        private const int COPY_BUFFER_SIZE = 64 * 1024;
        private readonly IFileSystemService _fs;
        private readonly DriveInfo? _drive;

        public FileSystemDeviceStorageClient(IFileSystemService fs, DriveInfo? drive)
        {
            _fs = fs ?? throw new ArgumentNullException(nameof(fs));
            _drive = drive;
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
            var buffer = new byte[COPY_BUFFER_SIZE];
            bool destCreated = false;
            bool completed = false;

            try
            {
                await using var sourceStream = new FileStream(sourceFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, COPY_BUFFER_SIZE, useAsync: true);
                await using var destStream = new FileStream(destinationDevicePath, FileMode.Create, FileAccess.Write, FileShare.None, COPY_BUFFER_SIZE, useAsync: true);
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
                    TryDeleteQuietly(destinationDevicePath);
                }
            }
        }

        public async Task DownloadFileAsync(string sourceDevicePath, string destinationLocalPath, CancellationToken cancellationToken = default)
        {
            var buffer = new byte[COPY_BUFFER_SIZE];
            bool destCreated = false;
            bool completed = false;

            try
            {
                await using var sourceStream = new FileStream(sourceDevicePath, FileMode.Open, FileAccess.Read, FileShare.Read, COPY_BUFFER_SIZE, useAsync: true);
                await using var destStream = new FileStream(destinationLocalPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, COPY_BUFFER_SIZE, useAsync: true);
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
                    TryDeleteQuietly(destinationLocalPath);
                }
            }
        }

        public DeviceStorageSpace GetStorageSpace(string currentPath)
            => ReadFileSystemStorageSpace(_drive);

        public bool IsFatalTransferException(string rootOrDestinationPath, Exception exception)
            => exception is DriveNotFoundException || !_fs.DirectoryExists(rootOrDestinationPath);

        private void TryDeleteQuietly(string filePath)
        {
            try
            {
                if (_fs.FileExists(filePath))
                {
                    _fs.DeleteFile(filePath);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "不完全ファイルの削除に失敗しました: {0}", filePath);
            }
        }
    }

    private sealed class MtpDeviceStorageClient : IDeviceStorageClient
    {
        private readonly MediaDevice _device;
        private readonly IFileSystemService _localFs;

        public MtpDeviceStorageClient(MediaDevice device, IFileSystemService localFs)
        {
            _device = device ?? throw new ArgumentNullException(nameof(device));
            _localFs = localFs ?? throw new ArgumentNullException(nameof(localFs));
        }

        public ConnectedDeviceKind Kind => ConnectedDeviceKind.Mtp;

        public bool IsConnected => _device.IsConnected;

        public void Connect() => _device.Connect();

        public void Disconnect() => _device.Disconnect();

        public bool DirectoryExists(string path) => _device.DirectoryExists(path);

        public void CreateDirectory(string path) => _device.CreateDirectory(path);

        public IEnumerable<string> GetDirectories(string path) => _device.GetDirectories(path);

        public IEnumerable<string> GetFiles(string path) => _device.GetFiles(path);

        public bool FileExists(string path) => _device.FileExists(path);

        public void DeleteFile(string path) => _device.DeleteFile(path);

        public void DeleteDirectory(string path, bool recursive = false) => _device.DeleteDirectory(path, recursive);

        public Task UploadFileAsync(string sourceFilePath, string destinationDevicePath, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _device.UploadFile(sourceFilePath, destinationDevicePath);
            return Task.CompletedTask;
        }

        public Task DownloadFileAsync(string sourceDevicePath, string destinationLocalPath, CancellationToken cancellationToken = default)
        {
            bool destCreated = false;
            bool completed = false;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                using (var destStream = new FileStream(destinationLocalPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    destCreated = true;
                    _device.DownloadFile(sourceDevicePath, destStream);
                    destStream.Flush();
                }

                cancellationToken.ThrowIfCancellationRequested();
                completed = true;
                return Task.CompletedTask;
            }
            finally
            {
                if (!completed && destCreated)
                {
                    try
                    {
                        if (_localFs.FileExists(destinationLocalPath))
                        {
                            _localFs.DeleteFile(destinationLocalPath);
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn(ex, "不完全な MTP 逆転送ファイルの削除に失敗しました: {0}", destinationLocalPath);
                    }
                }
            }
        }

        public DeviceStorageSpace GetStorageSpace(string currentPath)
        {
            if (!_device.IsConnected)
            {
                return DeviceStorageSpace.Empty;
            }

            try
            {
                var drives = _device.GetDrives();
                if (drives != null && drives.Length > 0)
                {
                    string normalizedPath = (currentPath ?? string.Empty).Replace('/', '\\').TrimStart('\\');
                    var matchedDrive = !string.IsNullOrEmpty(normalizedPath)
                        ? drives.FirstOrDefault(d =>
                            !string.IsNullOrWhiteSpace(d.Name)
                            && normalizedPath.StartsWith(d.Name.Trim('\\'), StringComparison.OrdinalIgnoreCase))
                        : null;

                    if (matchedDrive != null && matchedDrive.TotalSize > 0)
                    {
                        return new DeviceStorageSpace(true, matchedDrive.TotalSize, matchedDrive.AvailableFreeSpace);
                    }

                    long total = 0L;
                    long free = 0L;
                    foreach (var d in drives)
                    {
                        if (d.TotalSize > 0)
                        {
                            total += d.TotalSize;
                            free += Math.Max(0L, d.AvailableFreeSpace);
                        }
                    }

                    if (total > 0)
                    {
                        return new DeviceStorageSpace(true, total, free);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "MTP ストレージ容量情報の取得に失敗しました。");
            }

            return DeviceStorageSpace.Empty;
        }

        public bool IsFatalTransferException(string rootOrDestinationPath, Exception exception)
            => IsMtpFatalTransferException(_device.IsConnected, exception);
    }

    /// <summary>
    /// MTP デバイス転送・逆取り込み中に発生した例外が、全体転送を中断すべき致命的な切断エラーかどうかを判定します
    /// </summary>
    /// <param name="isConnected">MTP デバイスの接続状態</param>
    /// <param name="exception">発生した例外</param>
    /// <returns>未接続またはデバイス切断系例外（Media Foundation 起因の 0xC00Dxxxx を除く）の場合は <see langword="true"/></returns>
    internal static bool IsMtpFatalTransferException(bool isConnected, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return !isConnected || DeviceTransferErrorMessageResolver.IsDeviceDisconnectionException(exception);
    }
}
