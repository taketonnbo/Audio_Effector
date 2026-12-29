using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Application.Ports;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Entities.DataTransfer;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// ポータブル機器（リムーバブルドライブ・MTP 機器）との接続検出、ディレクトリ探索、重複判定、
/// 容量取得、既定フォルダ管理、楽曲ファイル転送、機器内コンテンツ管理、逆同期を統括するアプリケーションサービス
/// </summary>
public class DataTransferApplicationService
{
    private static readonly char[] PathSeparators = { '\\', '/' };

    private readonly IDeviceTransferGateway _deviceTransferGateway;
    private readonly IAudioTranscodeService? _audioTranscodeService;
    private readonly ISettingsService? _settingsService;
    private readonly ILrcParser? _lrcParser;
    private readonly IDeviceStorageGateway? _deviceStorageGateway;
    private readonly IFileSystemService _fileSystemService;
    private readonly IAppLogger? _logger;

    /// <summary>
    /// 接続デバイス検出ゲートウェイが構成されているかどうかを取得します
    /// </summary>
    public bool HasDeviceStorageGateway => _deviceStorageGateway != null;

    /// <summary>
    /// 接続デバイスのストレージ操作クライアントを生成するファクトリを取得します
    /// </summary>
    public DeviceStorageClientFactory StorageClientFactory { get; }

    /// <summary>
    /// <see cref="DataTransferApplicationService"/> を初期化します
    /// </summary>
    /// <param name="deviceTransferGateway">デバイス転送ゲートウェイ</param>
    /// <param name="audioTranscodeService">音声変換サービス（省略時は変換なし）</param>
    /// <param name="settingsService">設定サービス（省略時は変換・LRC同梱・既定フォルダ永続化無効）</param>
    /// <param name="lrcParser">LRC 生成元種別判別パーサー（省略時は LRC 同梱無効）</param>
    /// <param name="deviceStorageGateway">接続デバイス検出およびストレージクライアント解決ゲートウェイ（任意）</param>
    /// <param name="fileSystemService">ローカルファイルシステム操作サービス（任意）</param>
    /// <param name="logger">アプリケーションロガー（任意。未指定時は Trace へ出力）</param>
    public DataTransferApplicationService(
        IDeviceTransferGateway deviceTransferGateway,
        IAudioTranscodeService? audioTranscodeService = null,
        ISettingsService? settingsService = null,
        ILrcParser? lrcParser = null,
        IDeviceStorageGateway? deviceStorageGateway = null,
        IFileSystemService? fileSystemService = null,
        IAppLogger? logger = null)
    {
        _deviceTransferGateway = deviceTransferGateway ?? throw new ArgumentNullException(nameof(deviceTransferGateway));
        _audioTranscodeService = audioTranscodeService;
        _settingsService = settingsService;
        _lrcParser = lrcParser;
        _deviceStorageGateway = deviceStorageGateway;
        _fileSystemService = fileSystemService ?? DefaultFileSystemService.Instance;
        _logger = logger;
        StorageClientFactory = new DeviceStorageClientFactory(_deviceStorageGateway, _fileSystemService);
    }

    // =========================================================================
    // UC-DEV-02, UC-DEV-16, UC-DEV-17, UC-DEV-18: 接続デバイス検出・接続管理
    // =========================================================================

    /// <summary>
    /// 現在接続されているリムーバブルドライブおよび MTP デバイスの一覧を取得します
    /// </summary>
    /// <returns>接続デバイス記述情報の一覧</returns>
    public IReadOnlyList<ConnectedDeviceDescriptor> GetConnectedDevices()
    {
        if (_deviceStorageGateway == null)
        {
            return Array.Empty<ConnectedDeviceDescriptor>();
        }

        return _deviceStorageGateway.GetConnectedDevices();
    }

    /// <summary>
    /// ポータブル機器またはリムーバブルドライブが接続されているかを確認します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>接続されている場合は <see langword="true"/></returns>
    public async Task<bool> IsDeviceConnectedAsync(CancellationToken cancellationToken = default)
    {
        return await _deviceTransferGateway.IsDeviceConnectedAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 指定されたデバイスクライアントへ接続します
    /// </summary>
    /// <param name="client">接続対象のデバイスクライアント</param>
    public void ConnectDevice(IDeviceStorageClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        client.Connect();
    }

    /// <summary>
    /// 指定されたデバイスクライアントから安全に切断します
    /// </summary>
    /// <param name="client">切断対象のデバイスクライアント</param>
    public void DisconnectDevice(IDeviceStorageClient? client)
    {
        if (client == null || !client.IsConnected)
        {
            return;
        }

        try
        {
            client.Disconnect();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"デバイス切断時にエラーが発生しました: {ex.Message}");
        }
    }

    // =========================================================================
    // UC-DEV-03: 機器内ディレクトリ一覧取得
    // =========================================================================

    /// <summary>
    /// 指定されたデバイスパス直下のフォルダおよびファイル一覧を取得します
    /// </summary>
    /// <param name="client">対象デバイスクライアント</param>
    /// <param name="path">探索対象のディレクトリパス</param>
    /// <returns>ディレクトリおよびファイルエントリの一覧</returns>
    public IReadOnlyList<DeviceDirectoryEntry> GetDirectoryEntries(IDeviceStorageClient client, string path)
    {
        ArgumentNullException.ThrowIfNull(client);
        var entries = new List<DeviceDirectoryEntry>();
        if (string.IsNullOrWhiteSpace(path) || !client.IsConnected)
        {
            return entries;
        }

        if (client.Kind == ConnectedDeviceKind.FileSystem && !client.DirectoryExists(path))
        {
            return entries;
        }

        foreach (var dir in client.GetDirectories(path))
        {
            entries.Add(new DeviceDirectoryEntry(Path.GetFileName(dir), dir, IsFolder: true));
        }

        foreach (var file in client.GetFiles(path))
        {
            entries.Add(new DeviceDirectoryEntry(Path.GetFileName(file), file, IsFolder: false));
        }

        return entries;
    }

    // =========================================================================
    // UC-DEV-04, UC-DEV-08: 重複判定・空き容量取得
    // =========================================================================

    /// <summary>
    /// デバイス上の指定フォルダ配下にある音声ファイルを非同期でインデックス化し、PC 側アルバム一覧と照合して既存トラック集合を返します
    /// </summary>
    /// <param name="client">対象デバイスクライアント</param>
    /// <param name="kind">デバイス接続方式</param>
    /// <param name="rootPath">デバイスのルートパス</param>
    /// <param name="currentPath">走査対象のディレクトリパス</param>
    /// <param name="pcAlbums">PC 側アルバム一覧</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>デバイス上に既に存在すると判定されたトラックの集合</returns>
    public async Task<IReadOnlySet<Track>> EvaluateTracksOnDeviceAsync(
        IDeviceStorageClient client,
        ConnectedDeviceKind kind,
        string? rootPath,
        string currentPath,
        IReadOnlyList<Album> pcAlbums,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var albumsSnapshot = pcAlbums ?? Array.Empty<Album>();
        bool recursive = !DevicePathHelper.IsDeviceRootPath(kind, rootPath, currentPath);
        var knownTargetFolders = recursive ? null : DataTransferTrackKeyHelper.CollectKnownTrackFolderTargets(albumsSnapshot);

        var deviceFileKeys = await Task.Run(
            () => DataTransferTrackKeyHelper.BuildDeviceAudioIndex(client, currentPath, recursive, knownTargetFolders, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        return DataTransferTrackKeyHelper.EvaluateTracksOnDevice(albumsSnapshot, deviceFileKeys);
    }

    /// <summary>
    /// 指定されたデバイスの総容量・空き容量を非同期で取得します
    /// </summary>
    /// <param name="client">対象デバイスクライアント</param>
    /// <param name="currentPath">現在表示中のパス</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>ストレージ容量情報</returns>
    public Task<DeviceStorageSpace> GetDeviceStorageSpaceAsync(
        IDeviceStorageClient client,
        string currentPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return client.GetStorageSpace(currentPath);
        }, cancellationToken);
    }

    // =========================================================================
    // UC-DEV-09, UC-DEV-20, UC-DEV-21: 機器ごとの既定フォルダ取得・登録・解除
    // =========================================================================

    /// <summary>
    /// 指定された機器識別子に登録されている既定転送先フォルダパスを取得します
    /// </summary>
    /// <param name="deviceKey">機器識別子</param>
    /// <returns>既定フォルダパス（未登録時は空文字）</returns>
    public string GetDefaultTransferFolder(string deviceKey)
    {
        if (string.IsNullOrWhiteSpace(deviceKey) || _settingsService == null)
        {
            return string.Empty;
        }

        try
        {
            var folders = SettingsServiceSyncBridge.LoadSettings(_settingsService)?.DeviceTransfer.DeviceDefaultTransferFolders;
            if (folders == null || folders.Count == 0)
            {
                return string.Empty;
            }

            if (folders.TryGetValue(deviceKey, out var savedPath) && !string.IsNullOrWhiteSpace(savedPath))
            {
                return savedPath;
            }

            foreach (var kv in folders)
            {
                if (string.Equals(kv.Key, deviceKey, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(kv.Value))
                {
                    return kv.Value;
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"既定フォルダ設定の読み込みに失敗しました: {ex.Message}");
        }

        return string.Empty;
    }

    /// <summary>
    /// 指定された機器識別子に対して既定転送先フォルダを登録・永続化します
    /// </summary>
    /// <param name="deviceKey">機器識別子</param>
    /// <param name="folderPath">登録する既定フォルダパス</param>
    public void SetDefaultTransferFolder(string deviceKey, string folderPath)
    {
        if (string.IsNullOrWhiteSpace(deviceKey) || string.IsNullOrWhiteSpace(folderPath))
        {
            return;
        }

        if (_settingsService != null)
        {
            SettingsServiceSyncBridge.UpdateSettings(
                _settingsService,
                settings => settings.WithDeviceTransfer(t => t.WithDeviceDefaultTransferFolder(deviceKey, folderPath)));
        }
    }

    /// <summary>
    /// 指定された機器識別子の既定転送先フォルダ設定を解除します
    /// </summary>
    /// <param name="deviceKey">機器識別子</param>
    public void ClearDefaultTransferFolder(string deviceKey)
    {
        if (string.IsNullOrWhiteSpace(deviceKey))
        {
            return;
        }

        if (_settingsService != null)
        {
            SettingsServiceSyncBridge.UpdateSettings(
                _settingsService,
                settings => settings.WithDeviceTransfer(t => t.WithDeviceDefaultTransferFolder(deviceKey, null)));
        }
    }

    // =========================================================================
    // UC-DEV-05: 機器への一括転送実行（重複スキップ・形式変換・LRC 同梱・進捗・中止）
    // =========================================================================

    /// <summary>
    /// 指定されたリクエストに基づき楽曲群を接続機器へ転送し、結果サマリを返します
    /// </summary>
    /// <param name="request">転送リクエスト</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>転送結果サマリ</returns>
    public Task<TransferResultSummary> TransferTracksAsync(
        DeviceTransferRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Tracks);

        return request.TargetDevice != null
            ? TransferTracksToClientAsync(request, cancellationToken)
            : TransferTracksViaGatewayAsync(request, cancellationToken);
    }

    // =========================================================================
    // UC-DEV-07, UC-DEV-19, UC-DEV-22, UC-DEV-23: 機器内アルバム／楽曲スキャン・遅延読込・削除
    // =========================================================================

    /// <summary>
    /// 接続機器内のアルバムおよび収録トラックを整列済み一覧として取得します
    /// </summary>
    /// <param name="request">スキャンリクエスト（省略時は既定ゲートウェイ経由で取得）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>アルバム一覧およびトラック一覧</returns>
    public async Task<DeviceAlbumScanResult> ScanDeviceAlbumsAsync(
        DeviceAlbumScanRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveRequest = request ?? new DeviceAlbumScanRequest();
        if (effectiveRequest.DeviceClient == null)
        {
            var gatewayTracks = await _deviceTransferGateway.GetDeviceTracksAsync(cancellationToken).ConfigureAwait(false);
            var gatewayAlbums = await _deviceTransferGateway.GetDeviceAlbumsAsync(cancellationToken).ConfigureAwait(false);
            return new DeviceAlbumScanResult(gatewayAlbums, gatewayTracks);
        }

        var deviceClient = effectiveRequest.DeviceClient;
        string basePath = effectiveRequest.BasePath ?? string.Empty;
        var pcAlbums = effectiveRequest.PcAlbums;

        var albums = await Task.Run<IReadOnlyList<DeviceAlbum>>(() =>
        {
            var loadedAlbums = new List<DeviceAlbum>();
            if (!deviceClient.IsConnected || string.IsNullOrWhiteSpace(basePath))
            {
                return loadedAlbums;
            }

            ScanDeviceDirectoryRecursive(deviceClient, basePath, loadedAlbums, cancellationToken);
            DataTransferAlbumSortHelper.SortAlbumsTracks(loadedAlbums, pcAlbums);
            return loadedAlbums.OrderBy(a => a.Artist).ThenBy(a => a.Title).ToList();
        }, cancellationToken).ConfigureAwait(false);

        var tracks = albums.SelectMany(a => a.Tracks).ToList();
        return new DeviceAlbumScanResult(albums, tracks);
    }

    /// <summary>
    /// ファイル列挙（<see cref="IDeviceStorageClient.GetFiles"/>）を行わず、ディレクトリ階層のみから
    /// 接続機器内のアルバム概要一覧（同名アルバムの <c>Various Artists</c> 統合・システムフォルダ除外含む）を高速取得します
    /// </summary>
    /// <param name="deviceClient">対象デバイスクライアント</param>
    /// <param name="basePath">走査の起点ディレクトリパス</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>未読み込み状態（<see cref="DeviceAlbum.AreTracksLoaded"/> が <see langword="false"/>）のアルバム一覧</returns>
    public Task<IReadOnlyList<DeviceAlbum>> ScanDeviceAlbumSummariesAsync(
        IDeviceStorageClient deviceClient,
        string basePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deviceClient);

        return Task.Run<IReadOnlyList<DeviceAlbum>>(() =>
        {
            var loadedAlbums = new List<DeviceAlbum>();
            if (!deviceClient.IsConnected || string.IsNullOrWhiteSpace(basePath))
            {
                return loadedAlbums;
            }

            var visitedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ScanDeviceAlbumSummariesRecursive(
                deviceClient,
                basePath,
                isRootBasePath: true,
                loadedAlbums,
                visitedPaths,
                cancellationToken);
            return loadedAlbums.OrderBy(a => a.Artist).ThenBy(a => a.Title).ToList();
        }, cancellationToken);
    }

    /// <summary>
    /// 指定された単一デバイスアルバムの関連フォルダ配下から対応音声ファイルをオンデマンド取得し、
    /// 収録トラック一覧の反映および楽曲順整列（PC 側トラック番号優先＋自然順）を行います
    /// </summary>
    /// <param name="deviceClient">対象デバイスクライアント</param>
    /// <param name="album">収録楽曲を読み込む対象のデバイスアルバム</param>
    /// <param name="pcAlbums">PC 側ライブラリのアルバム一覧（トラック番号参照用・任意）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>整列済みの収録トラック一覧</returns>
    public Task<IReadOnlyList<DeviceTrack>> LoadDeviceAlbumTracksAsync(
        IDeviceStorageClient deviceClient,
        DeviceAlbum album,
        IReadOnlyList<Album>? pcAlbums = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deviceClient);
        ArgumentNullException.ThrowIfNull(album);

        return Task.Run<IReadOnlyList<DeviceTrack>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!deviceClient.IsConnected)
            {
                return Array.Empty<DeviceTrack>();
            }

            var folderPaths = album.FolderPaths.Count > 0
                ? album.FolderPaths
                : (!album.Path.IsEmpty ? new[] { album.Path } : Array.Empty<DevicePath>());

            var collectedTracks = new List<DeviceTrack>();
            foreach (var folderPath in folderPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (folderPath.IsEmpty)
                {
                    continue;
                }

                if (deviceClient.Kind == ConnectedDeviceKind.FileSystem
                    && !deviceClient.DirectoryExists(folderPath.Value))
                {
                    continue;
                }

                string? parentDir = deviceClient.Kind == ConnectedDeviceKind.FileSystem
                    ? Path.GetDirectoryName(folderPath.Value)
                    : DevicePathHelper.GetParentDirectory(folderPath.Value);
                string artistName = (!string.IsNullOrEmpty(parentDir) ? Path.GetFileName(parentDir) : null) ?? album.Artist;

                foreach (var file in deviceClient.GetFiles(folderPath.Value))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!AudioPath.SupportedExtensions.Contains(Path.GetExtension(file).ToLower(CultureInfo.InvariantCulture)))
                    {
                        continue;
                    }

                    collectedTracks.Add(new DeviceTrack(Path.GetFileName(file), artistName, album.Title, file));
                }
            }

            album.ReplaceTracks(collectedTracks);
            DataTransferAlbumSortHelper.SortAlbumTracks(album, pcAlbums);
            return album.Tracks.ToList();
        }, cancellationToken);
    }

    /// <summary>
    /// 接続機器上の指定された楽曲ファイルまたはアルバムフォルダを削除します
    /// </summary>
    /// <param name="request">削除リクエスト</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>削除成功時は <see langword="true"/></returns>
    public async Task<bool> DeleteDeviceContentAsync(
        DeviceContentDeleteRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.DeviceClient == null)
        {
            return await _deviceTransferGateway.DeleteDeviceTrackAsync(
                request.DeviceFilePath ?? string.Empty,
                cancellationToken).ConfigureAwait(false);
        }

        if (request.Album != null)
        {
            await DeleteAlbumFromClientAsync(
                request.DeviceClient,
                request.Album,
                request.DeviceRootPath,
                cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (string.IsNullOrWhiteSpace(request.DeviceFilePath))
        {
            return false;
        }

        await DeleteTrackFromClientAsync(
            request.DeviceClient,
            request.DeviceFilePath,
            request.DeviceRootPath,
            cancellationToken).ConfigureAwait(false);
        return true;
    }

    // =========================================================================
    // UC-DEV-14: 機器からの PC ライブラリ逆同期（取り込み）
    // =========================================================================

    /// <summary>
    /// デバイス上の楽曲一覧を PC 側の指定ルートフォルダ配下（Artist\Album\FileName）へ逆転送（インポート）します
    /// </summary>
    /// <param name="sourceDevice">転送元の接続デバイスクライアント</param>
    /// <param name="sourceRootPath">転送元デバイスのルートまたは基準パス</param>
    /// <param name="items">取り込み対象の（アルバム, トラック）一覧</param>
    /// <param name="destinationRoot">PC 側の保存先ルートフォルダ</param>
    /// <param name="detailProgress">詳細進捗通知</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>逆転送結果サマリ</returns>
    public Task<TransferResultSummary> ImportTracksFromDeviceAsync(
        IDeviceStorageClient? sourceDevice,
        string? sourceRootPath,
        IReadOnlyList<(DeviceAlbum Album, DeviceTrack Track)> items,
        string destinationRoot,
        IProgress<TransferProgressInfo>? detailProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);

        return Task.Run(async () =>
        {
            var failedItems = new List<TransferFailedItem>();
            int total = items.Count;
            int processed = 0;
            int successCount = 0;
            int skippedCount = 0;
            bool wasCancelled = false;
            bool wasAbortedByFatalError = false;
            string? fatalErrorMessage = null;

            if (sourceDevice == null || (sourceDevice.Kind == ConnectedDeviceKind.Mtp && !sourceDevice.IsConnected))
            {
                return CreateImportFatalSummary("MTP デバイスが接続されていません。", failedItems);
            }

            if (sourceDevice.Kind == ConnectedDeviceKind.FileSystem
                && !string.IsNullOrWhiteSpace(sourceRootPath)
                && !sourceDevice.DirectoryExists(sourceRootPath))
            {
                return CreateImportFatalSummary("接続ドライブまたは機器フォルダが見つかりません。", failedItems);
            }

            foreach (var (album, track) in items)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    wasCancelled = true;
                    break;
                }

                string fileName = DevicePathHelper.ResolveImportFileName(track);
                string displayTitle = !string.IsNullOrWhiteSpace(track.Title) ? track.Title : fileName;
                int currentDisplayIndex = processed + 1;

                try
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (string.IsNullOrWhiteSpace(track.Path) || string.IsNullOrWhiteSpace(fileName))
                    {
                        failedItems.Add(new TransferFailedItem(displayTitle, fileName, "デバイス上のファイルパスが無効です。"));
                        processed++;
                        ReportProgress(null, detailProgress, processed, total, fileName, "エラー");
                        continue;
                    }

                    string artistFolder = DataTransferTrackKeyHelper.SanitizeFolderName(DevicePathHelper.ResolveImportArtistName(album, track));
                    string albumFolder = DataTransferTrackKeyHelper.SanitizeFolderName(DevicePathHelper.ResolveImportAlbumName(album, track));
                    string targetDir = Path.Combine(destinationRoot, artistFolder, albumFolder);
                    string destPath = Path.Combine(targetDir, fileName);

                    string fullTargetDir = Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string fullDestPath = Path.GetFullPath(destPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (!DevicePathHelper.IsPathWithinDirectory(destPath, targetDir)
                        || string.Equals(fullDestPath, fullTargetDir, StringComparison.OrdinalIgnoreCase))
                    {
                        failedItems.Add(new TransferFailedItem(displayTitle, fileName, "保存先ファイルパスが無効です。"));
                        processed++;
                        ReportProgress(null, detailProgress, processed, total, fileName, "エラー");
                        continue;
                    }

                    if (_fileSystemService.FileExists(destPath))
                    {
                        skippedCount++;
                        processed++;
                        ReportProgress(null, detailProgress, processed, total, fileName, "スキップ中...");
                        continue;
                    }

                    if (!_fileSystemService.DirectoryExists(targetDir))
                    {
                        _fileSystemService.CreateDirectory(targetDir);
                    }

                    double prePercent = total > 0 ? (double)processed / total * 100.0 : 0.0;
                    detailProgress?.Report(new TransferProgressInfo(currentDisplayIndex, total, prePercent, fileName, "取り込み中..."));

                    if (sourceDevice.Kind == ConnectedDeviceKind.FileSystem && !sourceDevice.FileExists(track.Path))
                    {
                        if (!string.IsNullOrWhiteSpace(sourceRootPath) && !sourceDevice.DirectoryExists(sourceRootPath))
                        {
                            failedItems.Add(new TransferFailedItem(displayTitle, fileName, "接続ドライブまたは機器フォルダが見つかりません。"));
                            processed++;
                            ReportProgress(null, detailProgress, processed, total, fileName, "エラー");
                            wasAbortedByFatalError = true;
                            fatalErrorMessage = "接続ドライブまたは機器フォルダにアクセスできなくなったため取り込みを中断しました。";
                            break;
                        }

                        failedItems.Add(new TransferFailedItem(displayTitle, fileName, "デバイス上のファイルが見つかりません。"));
                        processed++;
                        ReportProgress(null, detailProgress, processed, total, fileName, "エラー");
                        continue;
                    }

                    await sourceDevice.DownloadFileAsync(track.Path, destPath, cancellationToken).ConfigureAwait(false);

                    successCount++;
                    processed++;
                    ReportProgress(null, detailProgress, processed, total, fileName, "取り込み中...");
                }
                catch (OperationCanceledException)
                {
                    wasCancelled = true;
                    break;
                }
                catch (Exception ex)
                {
                    LogError($"デバイス楽曲の逆転送に失敗しました (path={track.Path}, hresult=0x{ex.HResult:X8})", ex);
                    string userReason = DeviceTransferErrorMessageResolver.ResolveErrorMessage(
                        ex,
                        isMtpDevice: sourceDevice.Kind == ConnectedDeviceKind.Mtp);
                    failedItems.Add(new TransferFailedItem(displayTitle, fileName, userReason));
                    processed++;
                    ReportProgress(null, detailProgress, processed, total, fileName, "エラー");

                    if (sourceDevice.Kind == ConnectedDeviceKind.Mtp
                        && sourceDevice.IsFatalTransferException(sourceRootPath ?? string.Empty, ex))
                    {
                        wasAbortedByFatalError = true;
                        fatalErrorMessage = DeviceTransferErrorMessageResolver.ResolveFatalAbortMessage(
                            ex,
                            isMtpDevice: true,
                            isImport: true);
                        break;
                    }

                    if (sourceDevice.Kind == ConnectedDeviceKind.FileSystem
                        && (ex is DriveNotFoundException
                            || !_fileSystemService.DirectoryExists(destinationRoot)
                            || (!string.IsNullOrWhiteSpace(sourceRootPath) && !sourceDevice.DirectoryExists(sourceRootPath))))
                    {
                        wasAbortedByFatalError = true;
                        fatalErrorMessage = DeviceTransferErrorMessageResolver.ResolveFatalAbortMessage(
                            ex,
                            isMtpDevice: false,
                            isImport: true);
                        break;
                    }
                }
            }

            return new TransferResultSummary(
                successCount: successCount,
                skippedCount: skippedCount,
                failedItems: failedItems,
                wasCancelled: wasCancelled,
                wasAbortedByFatalError: wasAbortedByFatalError,
                fatalErrorMessage: fatalErrorMessage,
                operationLabel: "取り込み");
        });
    }

    // =========================================================================
    // 内部実装
    // =========================================================================

    private async Task<TransferResultSummary> TransferTracksViaGatewayAsync(
        DeviceTransferRequest request,
        CancellationToken cancellationToken)
    {
        var trackList = request.Tracks as IReadOnlyList<Track> ?? request.Tracks.ToList();
        if (trackList.Count == 0)
        {
            return new TransferResultSummary(0, 0);
        }

        int successCount = 0;
        var failedItems = new List<TransferFailedItem>();
        bool wasCancelled = false;
        int total = trackList.Count;

        var (resolvedTranscode, resolvedLrc) = DeviceTransferOptionsHelper.ResolveTransferOptions(_settingsService);
        var transcodeOptions = request.TranscodeOptions ?? resolvedTranscode;
        var lrcTransferOptions = request.LrcTransferOptions ?? resolvedLrc;

        for (int i = 0; i < total; i++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                wasCancelled = true;
                break;
            }

            var track = trackList[i];
            string sourceFilePath = track.FilePath.Value;
            string sourceFileName = track.FilePath.FileName;
            string displayTitle = !string.IsNullOrWhiteSpace(track.Title) ? track.Title : sourceFileName;

            try
            {
                bool success;
                string transferredFileName;
                if (_audioTranscodeService != null && _audioTranscodeService.NeedsTranscode(sourceFilePath, transcodeOptions))
                {
                    string phaseText = ResolveTranscodePhaseText(sourceFilePath);
                    request.DetailProgress?.Report(new TransferProgressInfo(i + 1, total, (double)i / total * 100.0, sourceFileName, phaseText));

                    using var prepared = await _audioTranscodeService.PrepareForTransferAsync(
                        sourceFilePath,
                        transcodeOptions,
                        cancellationToken).ConfigureAwait(false);
                    transferredFileName = !string.IsNullOrWhiteSpace(prepared.TargetFileName)
                        ? prepared.TargetFileName
                        : Path.GetFileName(prepared.OutputFilePath);

                    request.DetailProgress?.Report(new TransferProgressInfo(i + 1, total, (double)i / total * 100.0, transferredFileName, "コピー中..."));
                    success = await _deviceTransferGateway.TransferTrackAsync(
                        prepared.OutputFilePath,
                        request.DestinationFolder,
                        null,
                        cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    transferredFileName = sourceFileName;
                    request.DetailProgress?.Report(new TransferProgressInfo(i + 1, total, (double)i / total * 100.0, transferredFileName, "コピー中..."));
                    success = await _deviceTransferGateway.TransferTrackAsync(
                        sourceFilePath,
                        request.DestinationFolder,
                        null,
                        cancellationToken).ConfigureAwait(false);
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    wasCancelled = true;
                    break;
                }

                if (success)
                {
                    successCount++;
                    await TryTransferCompanionLrcAsync(
                        sourceFilePath,
                        transferredFileName,
                        request.DestinationFolder,
                        lrcTransferOptions,
                        cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    failedItems.Add(new TransferFailedItem(displayTitle, sourceFileName, "ファイルの転送に失敗しました。"));
                }
            }
            catch (OperationCanceledException)
            {
                wasCancelled = true;
                break;
            }
            catch (Exception ex)
            {
                LogError($"トラック転送中にエラーが発生しました (path={track.FilePath}, hresult=0x{ex.HResult:X8})", ex);
                string userReason = DeviceTransferErrorMessageResolver.ResolveErrorMessage(ex);
                failedItems.Add(new TransferFailedItem(displayTitle, sourceFileName, userReason));
            }

            double ratio = (double)(i + 1) / total;
            request.Progress?.Report(ratio);
            request.DetailProgress?.Report(new TransferProgressInfo(i + 1, total, ratio * 100.0, sourceFileName, "処理完了"));
        }

        return new TransferResultSummary(
            successCount: successCount,
            skippedCount: 0,
            failedItems: failedItems,
            wasCancelled: wasCancelled);
    }

    private Task<TransferResultSummary> TransferTracksToClientAsync(
        DeviceTransferRequest request,
        CancellationToken cancellationToken)
    {
        var targetDevice = request.TargetDevice!;
        var tracksToTransfer = request.Tracks as IReadOnlyList<Track> ?? request.Tracks.ToList();
        var (resolvedTranscode, resolvedLrc) = DeviceTransferOptionsHelper.ResolveTransferOptions(_settingsService);
        var effectiveTranscodeOptions = request.TranscodeOptions ?? resolvedTranscode;
        var effectiveLrcOptions = request.LrcTransferOptions ?? resolvedLrc;
        var transcoder = _audioTranscodeService ?? PassthroughAudioTranscodeService.Instance;

        var albumsSnapshot = request.PcAlbums ?? Array.Empty<Album>();
        var fallbackIdentities = DataTransferTrackKeyHelper.BuildFallbackAlbumIdentitiesIfNeeded(albumsSnapshot);
        var primaryDirOwners = DataTransferTrackKeyHelper.BuildPrimaryDirectoryOwnerMap(albumsSnapshot, fallbackIdentities);
        var destinationMetadataByTrack = DataTransferTrackKeyHelper.BuildTrackDestinationMetadataMap(albumsSnapshot, tracksToTransfer, fallbackIdentities);

        return Task.Run(async () =>
        {
            EnsureTransferDestinationWithinRoot(targetDevice.Kind, request.DestinationFolder, request.DeviceRootPath);

            var directoryFileKeysCache = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var failedItems = new List<TransferFailedItem>();
            int total = tracksToTransfer.Count;
            int processed = 0;
            int successCount = 0;
            int skippedCount = 0;
            bool wasCancelled = false;
            bool wasAbortedByFatalError = false;
            string? fatalErrorMessage = null;

            foreach (var track in tracksToTransfer)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    wasCancelled = true;
                    break;
                }

                string sourceFileName = track.FilePath.FileName;
                string displayTitle = !string.IsNullOrWhiteSpace(track.Title) ? track.Title : sourceFileName;
                int currentDisplayIndex = processed + 1;

                if (string.IsNullOrWhiteSpace(track.FilePath) || !_fileSystemService.FileExists(track.FilePath))
                {
                    failedItems.Add(new TransferFailedItem(displayTitle, sourceFileName, "元の楽曲ファイルが見つかりません。"));
                    processed++;
                    ReportProgress(request.Progress, request.DetailProgress, processed, total, sourceFileName, "エラー（ファイル不在）");
                    continue;
                }

                string? destPathForCleanup = null;
                string? boundaryViolationMessage = null;
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var metadata = destinationMetadataByTrack.TryGetValue(track, out var resolvedMeta)
                        ? resolvedMeta
                        : new DataTransferTrackKeyHelper.TrackDestinationMetadata(
                            null,
                            DataTransferTrackKeyHelper.ResolveEffectiveDestinationArtist(track, representativeArtist: null),
                            track.Album);
                    var candidateDirs = DataTransferTrackKeyHelper.ResolveEffectiveCandidateDirectories(
                        track,
                        metadata.OwnerAlbum,
                        metadata.RepresentativeArtist,
                        metadata.RepresentativeAlbum,
                        primaryDirOwners);
                    var (artist, album) = candidateDirs[0];

                    string targetFileName = transcoder.ResolveTargetFileName(track.FilePath, effectiveTranscodeOptions);
                    string expectedFileKey = DataTransferTrackKeyHelper.NormalizeTrackDuplicateKey(track.FilePath);

                    string artistDir = Path.Combine(request.DestinationFolder, artist);
                    string targetDir = Path.Combine(artistDir, album);
                    string destPath = Path.Combine(targetDir, targetFileName);

                    if (!IsTransferTargetWithinBounds(targetDevice.Kind, artistDir, targetDir, destPath, request.DestinationFolder, request.DeviceRootPath))
                    {
                        boundaryViolationMessage = $"デバイスルート境界外のパスへは転送できません: {destPath}";
                    }
                    else if (CheckDeviceTrackAlreadyExists(targetDevice, request.DestinationFolder, candidateDirs, expectedFileKey, directoryFileKeysCache))
                    {
                        skippedCount++;
                        processed++;
                        ReportProgress(request.Progress, request.DetailProgress, processed, total, targetFileName, "スキップ中...");
                        continue;
                    }
                    else
                    {
                        if (targetDevice.Kind == ConnectedDeviceKind.Mtp && !targetDevice.DirectoryExists(artistDir))
                        {
                            targetDevice.CreateDirectory(artistDir);
                        }

                        if (!targetDevice.DirectoryExists(targetDir))
                        {
                            targetDevice.CreateDirectory(targetDir);
                        }

                        double preTrackPercent = total > 0 ? (double)processed / total * 100.0 : 0.0;
                        if (transcoder.NeedsTranscode(track.FilePath, effectiveTranscodeOptions))
                        {
                            string transcodePhase = ResolveTranscodePhaseText(track.FilePath);
                            request.DetailProgress?.Report(new TransferProgressInfo(currentDisplayIndex, total, preTrackPercent, sourceFileName, transcodePhase));
                        }

                        using var prepared = await transcoder.PrepareForTransferAsync(track.FilePath, effectiveTranscodeOptions, cancellationToken).ConfigureAwait(false);
                        cancellationToken.ThrowIfCancellationRequested();

                        request.DetailProgress?.Report(new TransferProgressInfo(currentDisplayIndex, total, preTrackPercent, targetFileName, "コピー中..."));
                        destPathForCleanup = destPath;
                        await targetDevice.UploadFileAsync(prepared.OutputFilePath, destPath, cancellationToken).ConfigureAwait(false);
                        if (cancellationToken.IsCancellationRequested)
                        {
                            TryCleanupIncompleteDeviceFile(targetDevice, destPath);
                            wasCancelled = true;
                            break;
                        }

                        destPathForCleanup = null;

                        if (!string.IsNullOrEmpty(expectedFileKey) && directoryFileKeysCache.TryGetValue(targetDir, out var cachedKeys))
                        {
                            cachedKeys.Add(expectedFileKey);
                        }

                        successCount++;
                        processed++;
                        ReportProgress(request.Progress, request.DetailProgress, processed, total, targetFileName, "コピー中...");

                        await TryTransferCompanionLrcToDeviceAsync(targetDevice, track.FilePath, destPath, effectiveLrcOptions, cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    if (!string.IsNullOrEmpty(destPathForCleanup))
                    {
                        TryCleanupIncompleteDeviceFile(targetDevice, destPathForCleanup);
                    }

                    wasCancelled = true;
                    break;
                }
                catch (Exception ex)
                {
                    if (!string.IsNullOrEmpty(destPathForCleanup))
                    {
                        TryCleanupIncompleteDeviceFile(targetDevice, destPathForCleanup);
                    }

                    LogError($"デバイスへのトラック転送に失敗しました (path={track.FilePath}, deviceKind={targetDevice.Kind}, hresult=0x{ex.HResult:X8})", ex);
                    string userReason = DeviceTransferErrorMessageResolver.ResolveErrorMessage(
                        ex,
                        isMtpDevice: targetDevice.Kind == ConnectedDeviceKind.Mtp);
                    failedItems.Add(new TransferFailedItem(displayTitle, sourceFileName, userReason));
                    processed++;
                    ReportProgress(request.Progress, request.DetailProgress, processed, total, sourceFileName, "エラー");

                    if (targetDevice.IsFatalTransferException(request.DestinationFolder, ex))
                    {
                        wasAbortedByFatalError = true;
                        fatalErrorMessage = DeviceTransferErrorMessageResolver.ResolveFatalAbortMessage(
                            ex,
                            isMtpDevice: targetDevice.Kind == ConnectedDeviceKind.Mtp,
                            isImport: false);
                        break;
                    }
                }

                if (boundaryViolationMessage != null)
                {
                    throw new InvalidOperationException(boundaryViolationMessage);
                }
            }

            return new TransferResultSummary(
                successCount: successCount,
                skippedCount: skippedCount,
                failedItems: failedItems,
                wasCancelled: wasCancelled,
                wasAbortedByFatalError: wasAbortedByFatalError,
                fatalErrorMessage: fatalErrorMessage);
        });
    }

    private static Task DeleteTrackFromClientAsync(
        IDeviceStorageClient deviceClient,
        string deviceFilePath,
        string? deviceRootPath,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureDeleteTargetWithinRoot(deviceClient.Kind, deviceFilePath, deviceRootPath);

            if (deviceClient.Kind == ConnectedDeviceKind.FileSystem)
            {
                if (deviceClient.FileExists(deviceFilePath))
                {
                    deviceClient.DeleteFile(deviceFilePath);
                }
            }
            else
            {
                deviceClient.DeleteFile(deviceFilePath);
            }
        }, cancellationToken);
    }

    private static Task DeleteAlbumFromClientAsync(
        IDeviceStorageClient deviceClient,
        DeviceAlbum album,
        string? deviceRootPath,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var albumPaths = ResolveAlbumDirectoryPaths(deviceClient.Kind, album);

            // 複数フォルダの一部でも境界外・不正パスが含まれる場合は一切削除せず事前に拒否する (CN-DEV-INV-001)
            foreach (var path in albumPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                EnsureDeleteTargetWithinRoot(deviceClient.Kind, path, deviceRootPath);
            }

            if (deviceClient.Kind == ConnectedDeviceKind.FileSystem)
            {
                foreach (var path in albumPaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (deviceClient.DirectoryExists(path))
                    {
                        deviceClient.DeleteDirectory(path, recursive: true);
                    }

                    string? parentArtistPath = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(parentArtistPath)
                        && IsPathStrictlyWithinDeviceRoot(deviceClient.Kind, parentArtistPath, deviceRootPath)
                        && deviceClient.DirectoryExists(parentArtistPath)
                        && !deviceClient.GetDirectories(parentArtistPath).Any()
                        && !deviceClient.GetFiles(parentArtistPath).Any())
                    {
                        deviceClient.DeleteDirectory(parentArtistPath, recursive: false);
                    }
                }
            }
            else
            {
                foreach (var path in albumPaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    deviceClient.DeleteDirectory(path, recursive: true);

                    string parentArtistPath = DevicePathHelper.GetParentDirectory(path);
                    if (!string.IsNullOrEmpty(parentArtistPath)
                        && IsPathStrictlyWithinDeviceRoot(deviceClient.Kind, parentArtistPath, deviceRootPath))
                    {
                        bool hasRemainingDirs = deviceClient.GetDirectories(parentArtistPath).Any();
                        bool hasRemainingFiles = deviceClient.GetFiles(parentArtistPath).Any();
                        if (!hasRemainingDirs && !hasRemainingFiles)
                        {
                            deviceClient.DeleteDirectory(parentArtistPath, recursive: true);
                        }
                    }
                }
            }
        }, cancellationToken);
    }

    private static List<string> ResolveAlbumDirectoryPaths(ConnectedDeviceKind kind, DeviceAlbum album)
    {
        var paths = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                return;
            }

            string trimmed = candidate.Trim();
            if (seen.Add(trimmed))
            {
                paths.Add(trimmed);
            }
        }

        foreach (var folderPath in album.FolderPaths)
        {
            if (!folderPath.IsEmpty)
            {
                TryAdd(folderPath.Value);
            }
        }

        if (!album.Path.IsEmpty)
        {
            TryAdd(album.Path.Value);
        }

        foreach (var track in album.Tracks)
        {
            string? trackDir = kind == ConnectedDeviceKind.FileSystem
                ? Path.GetDirectoryName(track.Path.Value)
                : DevicePathHelper.GetParentDirectory(track.Path.Value);
            TryAdd(trackDir);
        }

        return paths;
    }

    private static void EnsureTransferDestinationWithinRoot(
        ConnectedDeviceKind kind,
        string destinationFolder,
        string? deviceRootPath)
    {
        if (string.IsNullOrWhiteSpace(destinationFolder) || ContainsParentTraversalSegment(destinationFolder))
        {
            throw new InvalidOperationException($"不正な転送先パスが指定されました: {destinationFolder}");
        }

        if (string.IsNullOrWhiteSpace(deviceRootPath))
        {
            return;
        }

        if (ContainsParentTraversalSegment(deviceRootPath)
            || !IsPathWithinOrEqualDeviceRoot(kind, destinationFolder, deviceRootPath))
        {
            throw new InvalidOperationException($"デバイスルート境界外のパスへは転送できません: {destinationFolder}");
        }
    }

    private static bool IsTransferTargetWithinBounds(
        ConnectedDeviceKind kind,
        string artistDir,
        string targetDir,
        string destPath,
        string destinationFolder,
        string? deviceRootPath)
    {
        if (!IsPathStrictlyWithinDeviceRoot(kind, artistDir, destinationFolder)
            || !IsPathStrictlyWithinDeviceRoot(kind, targetDir, destinationFolder)
            || !IsPathStrictlyWithinDeviceRoot(kind, destPath, destinationFolder))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(deviceRootPath)
            && (!IsPathStrictlyWithinDeviceRoot(kind, artistDir, deviceRootPath)
                || !IsPathStrictlyWithinDeviceRoot(kind, targetDir, deviceRootPath)
                || !IsPathStrictlyWithinDeviceRoot(kind, destPath, deviceRootPath)))
        {
            return false;
        }

        return true;
    }

    private static bool IsPathWithinOrEqualDeviceRoot(
        ConnectedDeviceKind kind,
        string targetPath,
        string deviceRootPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath)
            || string.IsNullOrWhiteSpace(deviceRootPath)
            || ContainsParentTraversalSegment(targetPath)
            || ContainsParentTraversalSegment(deviceRootPath))
        {
            return false;
        }

        if (kind == ConnectedDeviceKind.FileSystem)
        {
            return DevicePathHelper.IsPathWithinDirectory(targetPath, deviceRootPath);
        }

        return DevicePathHelper.IsDestinationWithinRootPath(targetPath, deviceRootPath);
    }

    private static void EnsureDeleteTargetWithinRoot(
        ConnectedDeviceKind kind,
        string targetPath,
        string? deviceRootPath)
    {
        if (string.IsNullOrWhiteSpace(deviceRootPath))
        {
            if (ContainsParentTraversalSegment(targetPath))
            {
                throw new InvalidOperationException($"不正な削除対象パスが指定されました: {targetPath}");
            }

            return;
        }

        if (!IsPathStrictlyWithinDeviceRoot(kind, targetPath, deviceRootPath))
        {
            throw new InvalidOperationException($"デバイスルート境界外のパスは削除できません: {targetPath}");
        }
    }

    private static bool IsPathStrictlyWithinDeviceRoot(
        ConnectedDeviceKind kind,
        string targetPath,
        string? deviceRootPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath) || ContainsParentTraversalSegment(targetPath))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(deviceRootPath))
        {
            return !DevicePathHelper.IsDeviceRootPath(kind, deviceRootPath, targetPath);
        }

        if (kind == ConnectedDeviceKind.FileSystem)
        {
            if (!DevicePathHelper.IsPathWithinDirectory(targetPath, deviceRootPath))
            {
                return false;
            }

            try
            {
                string fullTarget = Path.GetFullPath(targetPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string fullRoot = Path.GetFullPath(deviceRootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return !string.Equals(fullTarget, fullRoot, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        return DevicePathHelper.IsDestinationWithinRootPath(targetPath, deviceRootPath)
            && !DevicePathHelper.AreDevicePathsEqual(targetPath, deviceRootPath);
    }

    private static bool ContainsParentTraversalSegment(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        foreach (var segment in path.Split(PathSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == "..")
            {
                return true;
            }
        }

        return false;
    }

    private static void ReportProgress(
        IProgress<double>? progress,
        IProgress<TransferProgressInfo>? detailProgress,
        int processed,
        int total,
        string fileName,
        string phaseText)
    {
        double percent = total > 0 ? (double)processed / total * 100.0 : 100.0;
        progress?.Report(percent);
        detailProgress?.Report(new TransferProgressInfo(processed, total, percent, fileName, phaseText));
    }

    private static TransferResultSummary CreateImportFatalSummary(string fatalErrorMessage, List<TransferFailedItem> failedItems)
        => new(
            successCount: 0,
            skippedCount: 0,
            failedItems: failedItems,
            wasAbortedByFatalError: true,
            fatalErrorMessage: fatalErrorMessage,
            operationLabel: "取り込み");

    private static bool CheckDeviceTrackAlreadyExists(
        IDeviceStorageClient targetDevice,
        string destinationFolder,
        IReadOnlyList<(string ArtistFolder, string AlbumFolder)> candidateDirs,
        string expectedFileKey,
        Dictionary<string, HashSet<string>> directoryFileKeysCache)
    {
        if (string.IsNullOrEmpty(expectedFileKey))
        {
            return false;
        }

        foreach (var (artistFolder, albumFolder) in candidateDirs)
        {
            string dir = Path.Combine(destinationFolder, artistFolder, albumFolder);
            if (!directoryFileKeysCache.TryGetValue(dir, out var fileKeys))
            {
                fileKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    if (targetDevice.DirectoryExists(dir))
                    {
                        foreach (var file in targetDevice.GetFiles(dir))
                        {
                            string ext = Path.GetExtension(file);
                            if (!AudioPath.SupportedExtensions.Contains(ext))
                            {
                                continue;
                            }

                            string key = DataTransferTrackKeyHelper.NormalizeTrackDuplicateKey(file);
                            if (!string.IsNullOrEmpty(key))
                            {
                                fileKeys.Add(key);
                            }
                        }
                    }
                }
                catch
                {
                    // 単一候補の確認失敗時は他候補チェックを継続
                }

                directoryFileKeysCache[dir] = fileKeys;
            }

            if (fileKeys.Contains(expectedFileKey))
            {
                return true;
            }
        }

        return false;
    }

    private async Task TryTransferCompanionLrcToDeviceAsync(
        IDeviceStorageClient targetDevice,
        string sourceAudioFilePath,
        string destinationAudioPath,
        LrcTransferOptions lrcTransferOptions,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CompanionLrcResolver.TryResolveCompanionLrcPath(
            sourceAudioFilePath,
            lrcTransferOptions,
            _lrcParser,
            out string lrcSourcePath,
            onWarning: (msg, ex) => Debug.WriteLine($"{msg}: {ex.Message}")))
        {
            return;
        }

        string lrcDestPath = Path.ChangeExtension(destinationAudioPath, ".lrc");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (targetDevice.Kind == ConnectedDeviceKind.Mtp && targetDevice.FileExists(lrcDestPath))
            {
                targetDevice.DeleteFile(lrcDestPath);
            }

            await targetDevice.UploadFileAsync(lrcSourcePath, lrcDestPath, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 同梱 .lrc の転送失敗は音声ファイル本体の転送成功・後続トラックの転送を妨げない
            Debug.WriteLine($"同梱 LRC ファイルの転送に失敗しました ({lrcSourcePath} -> {lrcDestPath}): {ex.Message}");
        }
    }

    private static void TryCleanupIncompleteDeviceFile(IDeviceStorageClient targetDevice, string destPath)
    {
        try
        {
            if (targetDevice.IsConnected && targetDevice.FileExists(destPath))
            {
                targetDevice.DeleteFile(destPath);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"不完全な転送ファイルのクリーンアップに失敗しました ({destPath}): {ex.Message}");
        }
    }

    private static void ScanDeviceDirectoryRecursive(
        IDeviceStorageClient deviceClient,
        string path,
        List<DeviceAlbum> loadedAlbums,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var files = deviceClient.GetFiles(path);
            var audioFiles = files
                .Where(f => AudioPath.SupportedExtensions.Contains(Path.GetExtension(f).ToLower(CultureInfo.InvariantCulture)))
                .ToList();

            if (audioFiles.Count > 0)
            {
                string albumName = Path.GetFileName(path) ?? "Unknown Album";
                string? parentDir = deviceClient.Kind == ConnectedDeviceKind.FileSystem
                    ? Path.GetDirectoryName(path)
                    : DevicePathHelper.GetParentDirectory(path);
                string artistName = (!string.IsNullOrEmpty(parentDir) ? Path.GetFileName(parentDir) : null) ?? "Unknown Artist";

                var existingAlbum = loadedAlbums.FirstOrDefault(a => string.Equals(a.Title, albumName, StringComparison.OrdinalIgnoreCase));
                if (existingAlbum != null)
                {
                    existingAlbum.AddFolderPath(path);
                    if (existingAlbum.Artist != artistName && !existingAlbum.Artist.Contains("Various Artists"))
                    {
                        existingAlbum.UpdateArtist("Various Artists");
                    }

                    foreach (var file in audioFiles)
                    {
                        existingAlbum.AddTrack(new DeviceTrack(Path.GetFileName(file), artistName, albumName, file));
                    }
                }
                else
                {
                    var deviceAlbum = new DeviceAlbum(albumName, artistName, path);
                    foreach (var file in audioFiles)
                    {
                        deviceAlbum.AddTrack(new DeviceTrack(Path.GetFileName(file), artistName, albumName, file));
                    }

                    loadedAlbums.Add(deviceAlbum);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error scanning directory {path}: {ex.Message}");
        }

        try
        {
            var dirs = deviceClient.GetDirectories(path);
            foreach (var dir in dirs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string name = Path.GetFileName(dir);
                if (ShouldSkipScanDirectory(deviceClient.Kind, name))
                {
                    continue;
                }

                ScanDeviceDirectoryRecursive(deviceClient, dir, loadedAlbums, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error scanning subdirectories in {path}: {ex.Message}");
        }
    }

    private static void ScanDeviceAlbumSummariesRecursive(
        IDeviceStorageClient deviceClient,
        string path,
        bool isRootBasePath,
        List<DeviceAlbum> loadedAlbums,
        HashSet<string> visitedPaths,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!visitedPaths.Add(path))
        {
            return;
        }

        List<string> validSubDirs = new();
        try
        {
            foreach (var dir in deviceClient.GetDirectories(path))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string name = Path.GetFileName(dir);
                if (ShouldSkipScanDirectory(deviceClient.Kind, name))
                {
                    continue;
                }

                validSubDirs.Add(dir);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error scanning summary subdirectories in {path}: {ex.Message}");
            return;
        }

        if (validSubDirs.Count > 0)
        {
            foreach (var subDir in validSubDirs)
            {
                ScanDeviceAlbumSummariesRecursive(
                    deviceClient,
                    subDir,
                    isRootBasePath: false,
                    loadedAlbums,
                    visitedPaths,
                    cancellationToken);
            }

            return;
        }

        if (isRootBasePath)
        {
            return;
        }

        string albumName = Path.GetFileName(path) ?? "Unknown Album";
        string? parentDir = deviceClient.Kind == ConnectedDeviceKind.FileSystem
            ? Path.GetDirectoryName(path)
            : DevicePathHelper.GetParentDirectory(path);
        string artistName = (!string.IsNullOrEmpty(parentDir) ? Path.GetFileName(parentDir) : null) ?? "Unknown Artist";

        var existingAlbum = loadedAlbums.FirstOrDefault(a => string.Equals(a.Title, albumName, StringComparison.OrdinalIgnoreCase));
        if (existingAlbum != null)
        {
            existingAlbum.AddFolderPath(path);
            if (!string.Equals(existingAlbum.Artist, artistName, StringComparison.OrdinalIgnoreCase)
                && !existingAlbum.Artist.Contains("Various Artists", StringComparison.OrdinalIgnoreCase))
            {
                existingAlbum.UpdateArtist("Various Artists");
            }
        }
        else
        {
            loadedAlbums.Add(new DeviceAlbum(albumName, artistName, path, areTracksLoaded: false));
        }
    }

    private static bool ShouldSkipScanDirectory(ConnectedDeviceKind kind, string? directoryName)
    {
        if (string.IsNullOrEmpty(directoryName) || directoryName.StartsWith('.'))
        {
            return true;
        }

        if (kind == ConnectedDeviceKind.FileSystem)
        {
            return directoryName == "System Volume Information" || directoryName == "$RECYCLE.BIN";
        }

        return directoryName is "Android"
            or "LOST.DIR"
            or "System Volume Information"
            or "Alarms"
            or "Notifications"
            or "Ringtones"
            or "Podcasts";
    }

    private static string ResolveTranscodePhaseText(string? sourceFilePath)
    {
        string ext = Path.GetExtension(sourceFilePath ?? string.Empty);
        if (ext.Equals(".flac", StringComparison.OrdinalIgnoreCase))
        {
            return "変換中 (FLAC → MP3)...";
        }

        if (ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            return "変換中 (MP4 → M4A)...";
        }

        return "変換中...";
    }

    private async Task TryTransferCompanionLrcAsync(
        string sourceAudioFilePath,
        string transferredAudioFileName,
        string destinationFolder,
        LrcTransferOptions lrcTransferOptions,
        CancellationToken cancellationToken)
    {
        if (!CompanionLrcResolver.TryResolveCompanionLrcPath(
            sourceAudioFilePath,
            lrcTransferOptions,
            _lrcParser,
            out string lrcSourceFilePath,
            onWarning: (msg, ex) => Debug.WriteLine($"{msg}: {ex.Message}")))
        {
            return;
        }

        string lrcDestinationFileName = Path.ChangeExtension(transferredAudioFileName, ".lrc");
        try
        {
            await _deviceTransferGateway.TransferCompanionFileAsync(
                lrcSourceFilePath,
                destinationFolder,
                lrcDestinationFileName,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogError($"同梱 LRC ファイルの転送に失敗しました (path={lrcSourceFilePath})", ex);
        }
    }

    private void LogError(string message, Exception exception)
    {
        if (_logger != null)
        {
            _logger.Error(message, exception);
            return;
        }

        Trace.TraceError($"[DataTransferApplicationService] {message}: {exception}");
    }

    private sealed class PassthroughAudioTranscodeService : IAudioTranscodeService
    {
        public static readonly PassthroughAudioTranscodeService Instance = new();

        public bool NeedsTranscode(string sourceFilePath, AudioTranscodeOptions options) => false;

        public string ResolveTargetFileName(string sourceFilePath, AudioTranscodeOptions options)
            => Path.GetFileName(sourceFilePath ?? string.Empty);

        public Task<TranscodedAudioResult> PrepareForTransferAsync(
            string sourceFilePath,
            AudioTranscodeOptions options,
            CancellationToken cancellationToken = default)
            => Task.FromResult(TranscodedAudioResult.Passthrough(sourceFilePath));
    }
}
