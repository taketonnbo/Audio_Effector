using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities.DataTransfer;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using NLog;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// Presentation 層の <see cref="MainViewModel.DeviceViewModel"/> を <see cref="ConnectedDeviceDescriptor"/> へ変換して
/// <see cref="DataTransferApplicationService.CreateDeviceStorageClient"/> へ橋渡しし、
/// テスト差し替え用の <see cref="DeviceBrowserViewModel.IMtpDeviceClient"/> のみ最小アダプタで委譲する内部ブリッジ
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
    /// <see cref="MainViewModel.DeviceViewModel"/> から <see cref="ConnectedDeviceDescriptor"/> を解決します
    /// </summary>
    /// <param name="device">対象デバイス情報</param>
    /// <returns>接続デバイス記述情報</returns>
    internal static ConnectedDeviceDescriptor ToDescriptor(MainViewModel.DeviceViewModel device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.Descriptor != null)
        {
            return device.Descriptor;
        }

        object? nativeHandle = device.Type == MainViewModel.DeviceType.MTP
            ? device.MtpDevice
            : device.Drive;
        var storageSpace = device.HasStorageInfo
            ? new DeviceStorageSpace(true, device.TotalSpaceBytes, device.FreeSpaceBytes)
            : DeviceStorageSpace.Empty;

        return new ConnectedDeviceDescriptor(
            deviceKey: device.DeviceKey,
            name: device.Name,
            kind: ToKind(device.Type),
            rootPath: device.RootPath,
            storageSpace: storageSpace,
            nativeHandle: nativeHandle);
    }

    /// <summary>
    /// テスト差し替え対応の <see cref="DeviceBrowserViewModel.IMtpDeviceClient"/> を <see cref="IDeviceStorageClient"/> へ最小ラップします
    /// </summary>
    /// <param name="mtpClient">MTP クライアント</param>
    /// <param name="fileSystemService">ローカルファイルシステムサービス</param>
    /// <returns>ラップされたストレージクライアント</returns>
    internal static IDeviceStorageClient WrapMtpClient(
        DeviceBrowserViewModel.IMtpDeviceClient mtpClient,
        IFileSystemService fileSystemService)
        => new TestMtpClientStorageAdapter(mtpClient, fileSystemService);

    /// <summary>
    /// 指定されたデバイス情報から <see cref="IDeviceStorageClient"/> を解決します。
    /// 通常実行経路では <see cref="DataTransferApplicationService.CreateDeviceStorageClient"/>（Infrastructure 層のゲートウェイ実装）を利用し、
    /// テストでカスタム MTP クライアント解決関数が差し替えられた場合のみ最小アダプタへ委譲します。
    /// </summary>
    /// <param name="service">データ転送アプリケーションサービス</param>
    /// <param name="device">対象デバイス情報</param>
    /// <param name="customResolveMtpClient">テスト差し替え用の MTP クライアント解決関数（通常経路は <see langword="null"/>）</param>
    /// <param name="fileSystemService">ローカルファイルシステムサービス</param>
    /// <returns>解決されたストレージクライアント（未接続・不明時は <see langword="null"/>）</returns>
    internal static IDeviceStorageClient? ResolveClient(
        DataTransferApplicationService service,
        MainViewModel.DeviceViewModel? device,
        Func<MainViewModel.DeviceViewModel, DeviceBrowserViewModel.IMtpDeviceClient?>? customResolveMtpClient,
        IFileSystemService fileSystemService)
    {
        ArgumentNullException.ThrowIfNull(service);
        if (device == null)
        {
            return null;
        }

        if (device.Type == MainViewModel.DeviceType.MTP && customResolveMtpClient != null)
        {
            var customClient = customResolveMtpClient(device);
            return customClient != null ? new TestMtpClientStorageAdapter(customClient, fileSystemService) : null;
        }

        var descriptor = ToDescriptor(device);
        var client = service.CreateDeviceStorageClient(descriptor);
        if (client != null)
        {
            return client;
        }

        // テスト環境でゲートウェイ未注入かつ実 MediaDevice を直接渡した場合の互換フォールバック
        if (device.Type == MainViewModel.DeviceType.MTP)
        {
            var fallbackMtp = DeviceBrowserViewModel.DefaultResolveMtpClient(device);
            return fallbackMtp != null ? new TestMtpClientStorageAdapter(fallbackMtp, fileSystemService) : null;
        }

        return null;
    }

    private sealed class TestMtpClientStorageAdapter : IDeviceStorageClient
    {
        private readonly DeviceBrowserViewModel.IMtpDeviceClient _mtpClient;
        private readonly IFileSystemService _localFs;

        public TestMtpClientStorageAdapter(
            DeviceBrowserViewModel.IMtpDeviceClient mtpClient,
            IFileSystemService localFs)
        {
            _mtpClient = mtpClient ?? throw new ArgumentNullException(nameof(mtpClient));
            _localFs = localFs ?? throw new ArgumentNullException(nameof(localFs));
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

        public void DeleteDirectory(string path, bool recursive = false) => _mtpClient.DeleteDirectory(path, recursive);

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

        public DeviceStorageSpace GetStorageSpace(string currentPath) => DeviceStorageSpace.Empty;

        public bool IsFatalTransferException(string rootOrDestinationPath, Exception exception)
            => !_mtpClient.IsConnected || exception is System.Runtime.InteropServices.COMException;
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
