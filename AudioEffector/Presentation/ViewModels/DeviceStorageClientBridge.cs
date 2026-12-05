using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities.DataTransfer;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using MediaDevices;
using NLog;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// Presentation 層の <see cref="MainViewModel.DeviceViewModel"/> やテスト用 <see cref="DeviceBrowserViewModel.IMtpDeviceClient"/> を
/// <see cref="IDeviceStorageClient"/> へ橋渡しし、<see cref="DataTransferApplicationService"/> 経由で実行するための内部ブリッジ
/// </summary>
internal static class DeviceStorageClientBridge
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    /// <summary>
    /// ステートレスな純粋計算メソッド（キー正規化・サニタイズ・ソート等）の委譲用共有インスタンス
    /// </summary>
    internal static DataTransferApplicationService StatelessService { get; } =
        new DataTransferApplicationService(NullDataTransferRepository.Instance);

    /// <summary>
    /// DI 未注入時や単体テスト時に指定依存を用いて <see cref="DataTransferApplicationService"/> を構築します
    /// </summary>
    /// <param name="audioTranscodeService">音声変換サービス</param>
    /// <param name="settingsService">設定サービス</param>
    /// <param name="lrcParser">LRC パーサー</param>
    /// <param name="fileSystemService">ファイルシステムサービス</param>
    /// <param name="gateway">接続デバイスゲートウェイ</param>
    /// <returns>構築された <see cref="DataTransferApplicationService"/></returns>
    internal static DataTransferApplicationService CreateService(
        IAudioTranscodeService? audioTranscodeService,
        ISettingsService? settingsService,
        ILrcParser? lrcParser,
        IFileSystemService fileSystemService,
        IDeviceStorageGateway? gateway = null)
    {
        return new DataTransferApplicationService(
            NullDataTransferRepository.Instance,
            audioTranscodeService: audioTranscodeService,
            settingsService: settingsService,
            lrcParser: lrcParser,
            deviceStorageGateway: gateway,
            fileSystemService: fileSystemService);
    }

    /// <summary>
    /// Presentation 層の <see cref="MainViewModel.DeviceType"/> を Application 層の <see cref="ConnectedDeviceKind"/> へ変換します
    /// </summary>
    /// <param name="type">Presentation 層のデバイス種別</param>
    /// <returns>Application 層の接続方式</returns>
    internal static ConnectedDeviceKind ToKind(MainViewModel.DeviceType type)
        => type == MainViewModel.DeviceType.MTP ? ConnectedDeviceKind.Mtp : ConnectedDeviceKind.FileSystem;

    /// <summary>
    /// Application 層の <see cref="ConnectedDeviceKind"/> を Presentation 層の <see cref="MainViewModel.DeviceType"/> へ変換します
    /// </summary>
    /// <param name="kind">Application 層の接続方式</param>
    /// <returns>Presentation 層のデバイス種別</returns>
    internal static MainViewModel.DeviceType ToViewModelType(ConnectedDeviceKind kind)
        => kind == ConnectedDeviceKind.Mtp ? MainViewModel.DeviceType.MTP : MainViewModel.DeviceType.FileSystem;

    /// <summary>
    /// ファイルシステムデバイス用の <see cref="IDeviceStorageClient"/> を生成します
    /// </summary>
    /// <param name="fileSystemService">ファイルシステムサービス</param>
    /// <param name="drive">対象ドライブ情報</param>
    /// <returns>ファイルシステム用クライアント</returns>
    internal static IDeviceStorageClient CreateFileSystemClient(IFileSystemService fileSystemService, DriveInfo? drive = null)
        => new FileSystemStorageClientAdapter(fileSystemService, drive);

    /// <summary>
    /// テスト差し替え対応の <see cref="DeviceBrowserViewModel.IMtpDeviceClient"/> を <see cref="IDeviceStorageClient"/> へラップします
    /// </summary>
    /// <param name="mtpClient">MTP クライアント</param>
    /// <param name="fileSystemService">ローカルファイルシステムサービス</param>
    /// <param name="nativeMediaDevice">ネイティブ MTP デバイス参照（任意）</param>
    /// <returns>ラップされたストレージクライアント</returns>
    internal static IDeviceStorageClient WrapMtpClient(
        DeviceBrowserViewModel.IMtpDeviceClient mtpClient,
        IFileSystemService fileSystemService,
        MediaDevice? nativeMediaDevice = null)
        => new MtpClientStorageAdapter(mtpClient, fileSystemService, nativeMediaDevice);

    /// <summary>
    /// 指定されたデバイス情報から <see cref="IDeviceStorageClient"/> を解決します
    /// </summary>
    /// <param name="device">対象デバイス情報</param>
    /// <param name="resolveMtpClient">MTP クライアント解決関数</param>
    /// <param name="fileSystemService">ローカルファイルシステムサービス</param>
    /// <returns>解決されたストレージクライアント（未接続・不明時は <see langword="null"/>）</returns>
    internal static IDeviceStorageClient? ResolveClient(
        MainViewModel.DeviceViewModel? device,
        Func<MainViewModel.DeviceViewModel, DeviceBrowserViewModel.IMtpDeviceClient?> resolveMtpClient,
        IFileSystemService fileSystemService)
    {
        if (device == null)
        {
            return null;
        }

        if (device.Type == MainViewModel.DeviceType.FileSystem)
        {
            return new FileSystemStorageClientAdapter(fileSystemService, device.Drive);
        }

        var mtpClient = resolveMtpClient(device);
        return mtpClient != null
            ? new MtpClientStorageAdapter(mtpClient, fileSystemService, device.MtpDevice)
            : null;
    }

    private sealed class FileSystemStorageClientAdapter : IDeviceStorageClient
    {
        private const int COPY_BUFFER_SIZE = 64 * 1024;
        private readonly IFileSystemService _fs;
        private readonly DriveInfo? _drive;

        public FileSystemStorageClientAdapter(IFileSystemService fs, DriveInfo? drive)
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
        {
            if (_drive == null)
            {
                return DeviceStorageSpace.Empty;
            }

            try
            {
                if (_drive.IsReady && _drive.TotalSize > 0)
                {
                    return new DeviceStorageSpace(true, _drive.TotalSize, _drive.AvailableFreeSpace);
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "ファイルシステムドライブの容量取得に失敗しました。");
            }

            return DeviceStorageSpace.Empty;
        }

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

    private sealed class MtpClientStorageAdapter : IDeviceStorageClient
    {
        private readonly DeviceBrowserViewModel.IMtpDeviceClient _mtpClient;
        private readonly IFileSystemService _localFs;
        private readonly MediaDevice? _nativeMediaDevice;

        public MtpClientStorageAdapter(
            DeviceBrowserViewModel.IMtpDeviceClient mtpClient,
            IFileSystemService localFs,
            MediaDevice? nativeMediaDevice)
        {
            _mtpClient = mtpClient ?? throw new ArgumentNullException(nameof(mtpClient));
            _localFs = localFs ?? throw new ArgumentNullException(nameof(localFs));
            _nativeMediaDevice = nativeMediaDevice;
        }

        public ConnectedDeviceKind Kind => ConnectedDeviceKind.Mtp;

        public bool IsConnected => _mtpClient.IsConnected;

        public void Connect() => _mtpClient.Connect();

        public void Disconnect() => _mtpClient.Disconnect();

        public bool DirectoryExists(string path) => _mtpClient.DirectoryExists(path);

        public void CreateDirectory(string path) => _mtpClient.CreateDirectory(path);

        public IEnumerable<string> GetDirectories(string path) => _mtpClient.GetDirectories(path);

        public IEnumerable<string> GetFiles(string path) => _mtpClient.GetFiles(path);

        public bool FileExists(string path) => _mtpClient.FileExists(path);

        public void DeleteFile(string path) => _mtpClient.DeleteFile(path);

        public void DeleteDirectory(string path, bool recursive = false)
        {
            _nativeMediaDevice?.DeleteDirectory(path, recursive);
        }

        public Task UploadFileAsync(string sourceFilePath, string destinationDevicePath, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _mtpClient.UploadFile(sourceFilePath, destinationDevicePath);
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
                    _mtpClient.DownloadFile(sourceDevicePath, destStream);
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
            if (_nativeMediaDevice == null || !_nativeMediaDevice.IsConnected)
            {
                return DeviceStorageSpace.Empty;
            }

            try
            {
                var drives = _nativeMediaDevice.GetDrives();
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
            => !_mtpClient.IsConnected || exception is COMException;
    }

    private sealed class NullDataTransferRepository : IDataTransferRepository
    {
        public static readonly NullDataTransferRepository Instance = new();

        public Task<bool> IsDeviceConnectedAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task<IReadOnlyList<DeviceTrack>> GetDeviceTracksAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<DeviceTrack>>(Array.Empty<DeviceTrack>());

        public Task<IReadOnlyList<DeviceAlbum>> GetDeviceAlbumsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<DeviceAlbum>>(Array.Empty<DeviceAlbum>());

        public Task<bool> TransferTrackAsync(AudioPath sourceFilePath, string destinationFolder, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
            => Task.FromResult(false);

        public Task<bool> TransferCompanionFileAsync(string sourceFilePath, string destinationFolder, string? destinationFileName = null, CancellationToken cancellationToken = default)
            => Task.FromResult(false);

        public Task<bool> DownloadTrackFromDeviceAsync(string deviceFilePath, string destinationFilePath, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
            => Task.FromResult(false);

        public Task<bool> DeleteDeviceTrackAsync(string deviceFilePath, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
    }
}
