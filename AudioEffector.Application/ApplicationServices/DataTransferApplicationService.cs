using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Entities.DataTransfer;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// ポータブル機器（リムーバブルドライブ・MTP 機器）との接続検出、ディレクトリ探索、重複判定、
/// 容量予測、既定フォルダ管理、楽曲ファイル転送、機器内コンテンツ管理、逆同期を統括するアプリケーションサービス
/// </summary>
public class DataTransferApplicationService
{
    private readonly IDataTransferRepository _dataTransferRepository;
    private readonly IAudioTranscodeService? _audioTranscodeService;
    private readonly ISettingsService? _settingsService;
    private readonly ILrcParser? _lrcParser;
    private readonly IDeviceStorageGateway? _deviceStorageGateway;
    private readonly IFileSystemService _fileSystemService;

    /// <summary>
    /// 接続デバイス検出ゲートウェイが構成されているかどうかを取得します
    /// </summary>
    public bool HasDeviceStorageGateway => _deviceStorageGateway != null;

    /// <summary>
    /// <see cref="DataTransferApplicationService"/> を初期化します
    /// </summary>
    /// <param name="dataTransferRepository">データ転送リポジトリ</param>
    /// <param name="audioTranscodeService">音声変換サービス（省略時は変換なし）</param>
    /// <param name="settingsService">設定サービス（省略時は変換・LRC同梱・既定フォルダ永続化無効）</param>
    /// <param name="lrcParser">LRC 生成元種別判別パーサー（省略時は LRC 同梱無効）</param>
    /// <param name="deviceStorageGateway">接続デバイス検出およびストレージクライアント解決ゲートウェイ（任意）</param>
    /// <param name="fileSystemService">ローカルファイルシステム操作サービス（任意）</param>
    public DataTransferApplicationService(
        IDataTransferRepository dataTransferRepository,
        IAudioTranscodeService? audioTranscodeService = null,
        ISettingsService? settingsService = null,
        ILrcParser? lrcParser = null,
        IDeviceStorageGateway? deviceStorageGateway = null,
        IFileSystemService? fileSystemService = null)
    {
        _dataTransferRepository = dataTransferRepository ?? throw new ArgumentNullException(nameof(dataTransferRepository));
        _audioTranscodeService = audioTranscodeService;
        _settingsService = settingsService;
        _lrcParser = lrcParser;
        _deviceStorageGateway = deviceStorageGateway;
        _fileSystemService = fileSystemService ?? FallbackLocalFileSystemService.Instance;
    }

    // =========================================================================
    // UC-DEV-02: 接続デバイス検出・接続管理
    // =========================================================================

    /// <summary>
    /// ポータブル機器またはリムーバブルドライブが接続されているかを確認します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>接続されている場合は <see langword="true"/></returns>
    public async Task<bool> IsDeviceConnectedAsync(CancellationToken cancellationToken = default)
    {
        return await _dataTransferRepository.IsDeviceConnectedAsync(cancellationToken);
    }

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
    /// 指定された接続デバイスに対するストレージ操作クライアントを生成します
    /// </summary>
    /// <param name="device">接続デバイス記述情報</param>
    /// <returns>操作クライアント（解決できない場合は <see langword="null"/>）</returns>
    public IDeviceStorageClient? CreateDeviceStorageClient(ConnectedDeviceDescriptor device)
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
    // UC-DEV-03: 機器内ディレクトリ一覧取得・階層遷移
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

    /// <summary>
    /// 現在表示中のデバイスパスに対する親ディレクトリパスを解決します
    /// </summary>
    /// <param name="kind">デバイス接続方式</param>
    /// <param name="currentPath">現在表示中のパス</param>
    /// <returns>親ディレクトリパス（これ以上遡れない場合は <see langword="null"/>）</returns>
    public string? GetParentDirectoryPath(ConnectedDeviceKind kind, string currentPath)
    {
        if (string.IsNullOrEmpty(currentPath))
        {
            return null;
        }

        if (kind == ConnectedDeviceKind.FileSystem)
        {
            return _fileSystemService.GetParentDirectory(currentPath);
        }

        if (currentPath == @"\" || currentPath == "/")
        {
            return null;
        }

        string? parentPath = Path.GetDirectoryName(currentPath);
        return string.IsNullOrEmpty(parentPath) ? @"\" : parentPath;
    }

    /// <summary>
    /// 指定パスがデバイスのルートディレクトリ直下であるかを判定します
    /// </summary>
    /// <param name="kind">デバイス接続方式</param>
    /// <param name="rootPath">デバイスのルートパス</param>
    /// <param name="path">判定対象パス</param>
    /// <returns>ルートディレクトリ直下の場合は <see langword="true"/></returns>
    public bool IsDeviceRootPath(ConnectedDeviceKind kind, string? rootPath, string path)
        => DataTransferTrackKeyHelper.IsDeviceRootPath(kind, rootPath, path);

    /// <summary>
    /// 指定された転送先パスがデバイスのルートパス配下（または一致）であるかをディレクトリ境界を考慮して判定します
    /// </summary>
    /// <param name="destinationFolder">検証対象の転送先フォルダパス</param>
    /// <param name="rootPath">デバイスのルートパス</param>
    /// <returns>ルートパス配下または一致する場合は <see langword="true"/></returns>
    public bool IsDestinationWithinRootPath(string destinationFolder, string? rootPath)
        => DataTransferTrackKeyHelper.IsDestinationWithinRootPath(destinationFolder, rootPath);

    // =========================================================================
    // UC-DEV-04, UC-DEV-08: 重複判定・空き容量取得・事前チェック計算
    // =========================================================================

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

    /// <summary>
    /// デバイス上の指定フォルダ配下にある音声ファイルの重複判定インデックスを非同期で構築します
    /// </summary>
    /// <param name="client">対象デバイスクライアント</param>
    /// <param name="kind">デバイス接続方式</param>
    /// <param name="rootPath">デバイスのルートパス</param>
    /// <param name="currentPath">走査対象のディレクトリパス</param>
    /// <param name="pcAlbums">PC 側アルバム一覧（ルート直下選択時の既知フォルダ限定走査に使用）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>正規化された重複判定キーのセット</returns>
    public Task<HashSet<string>> BuildDeviceAudioIndexAsync(
        IDeviceStorageClient client,
        ConnectedDeviceKind kind,
        string? rootPath,
        string currentPath,
        IReadOnlyList<Album> pcAlbums,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        bool recursive = !DataTransferTrackKeyHelper.IsDeviceRootPath(kind, rootPath, currentPath);
        var knownTargetFolders = recursive ? null : DataTransferTrackKeyHelper.CollectKnownTrackFolderTargets(pcAlbums ?? Array.Empty<Album>());

        return Task.Run(
            () => DataTransferTrackKeyHelper.BuildDeviceAudioIndex(client, currentPath, recursive, knownTargetFolders, cancellationToken),
            cancellationToken);
    }

    /// <summary>
    /// デバイス上の指定フォルダ配下にある音声ファイルの重複判定インデックスを同期的に構築します
    /// </summary>
    /// <param name="client">対象デバイスクライアント</param>
    /// <param name="rootPath">走査対象のルートパス</param>
    /// <param name="recursive">サブフォルダを再帰走査する場合は <see langword="true"/></param>
    /// <param name="knownTargetFolders">非再帰走査時に限定照合する既知フォルダマップ（省略時は直下のみ）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>正規化された重複判定キーのセット</returns>
    public HashSet<string> BuildDeviceAudioIndex(
        IDeviceStorageClient client,
        string rootPath,
        bool recursive,
        IReadOnlyDictionary<string, HashSet<string>>? knownTargetFolders = null,
        CancellationToken cancellationToken = default)
        => DataTransferTrackKeyHelper.BuildDeviceAudioIndex(client, rootPath, recursive, knownTargetFolders, cancellationToken);

    /// <summary>
    /// PC ライブラリ内の楽曲から、転送先となり得る既知の「アーティストフォルダ → アルバムフォルダ集合」マップを構築します
    /// </summary>
    /// <param name="albums">対象アルバム一覧</param>
    /// <returns>アーティストフォルダ名をキー、配下の候補アルバムフォルダ名集合を値とするマップ</returns>
    public Dictionary<string, HashSet<string>> CollectKnownTrackFolderTargets(IReadOnlyList<Album> albums)
        => DataTransferTrackKeyHelper.CollectKnownTrackFolderTargets(albums ?? Array.Empty<Album>());

    /// <summary>
    /// 構築したデバイスファイルインデックスと PC 側アルバム一覧を照合し、デバイス上に既に存在するトラック集合を返します
    /// </summary>
    /// <param name="albums">照合対象の PC 側アルバム一覧</param>
    /// <param name="deviceFileKeys">デバイス上の正規化済み重複判定キーセット</param>
    /// <returns>デバイス上に既に存在すると判定されたトラックの集合</returns>
    public IReadOnlySet<Track> EvaluateTracksOnDevice(
        IReadOnlyList<Album> albums,
        IReadOnlySet<string> deviceFileKeys)
        => DataTransferTrackKeyHelper.EvaluateTracksOnDevice(albums, deviceFileKeys);

    /// <summary>
    /// 転送対象トラック群・変換設定・接続機器の空き容量情報から、転送前確認・警告用の事前チェック結果を構築します
    /// </summary>
    /// <param name="tracksToTransfer">転送対象の未転送トラック一覧</param>
    /// <param name="transcodeOptions">適用される音声フォーマット変換オプション</param>
    /// <param name="storageSpace">接続機器の容量情報</param>
    /// <param name="getFileSizeBytes">ファイルサイズ取得関数（省略時は <see cref="IFileSystemService.GetFileLength"/> を使用）</param>
    /// <returns>事前チェック結果</returns>
    public TransferPrecheckSummary BuildTransferPrecheckSummary(
        IReadOnlyList<Track> tracksToTransfer,
        AudioTranscodeOptions transcodeOptions,
        DeviceStorageSpace storageSpace,
        Func<string, long>? getFileSizeBytes = null)
    {
        ArgumentNullException.ThrowIfNull(tracksToTransfer);
        ArgumentNullException.ThrowIfNull(transcodeOptions);

        Func<string, long> sizeResolver = getFileSizeBytes ?? (path => _fileSystemService.GetFileLength(path));

        long requiredBytes = 0L;
        int mp4ToM4aCount = 0;
        int flacToMp3Count = 0;
        int copyOnlyCount = 0;

        foreach (var track in tracksToTransfer)
        {
            string filePath = track.FilePath.Value;
            requiredBytes += Math.Max(0L, sizeResolver(filePath));

            string ext = Path.GetExtension(filePath);
            if (transcodeOptions.ConvertMp4ToM4a && ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            {
                mp4ToM4aCount++;
            }
            else if (transcodeOptions.ConvertFlacToMp3 && ext.Equals(".flac", StringComparison.OrdinalIgnoreCase))
            {
                flacToMp3Count++;
            }
            else
            {
                copyOnlyCount++;
            }
        }

        return new TransferPrecheckSummary(
            totalTrackCount: tracksToTransfer.Count,
            requiredBytes: requiredBytes,
            hasStorageInfo: storageSpace.HasInfo,
            freeSpaceBytes: storageSpace.HasInfo ? storageSpace.FreeBytes : 0L,
            mp4ToM4aCount: mp4ToM4aCount,
            flacToMp3Count: flacToMp3Count,
            copyOnlyCount: copyOnlyCount);
    }

    /// <summary>
    /// 重複判定用にファイルパスまたはファイル名から拡張子を除去・正規化したキーを生成します
    /// </summary>
    /// <param name="fileNameOrPath">ファイル名またはファイルパス</param>
    /// <returns>正規化された重複判定キー</returns>
    public string NormalizeTrackDuplicateKey(string? fileNameOrPath)
        => DataTransferTrackKeyHelper.NormalizeTrackDuplicateKey(fileNameOrPath);

    /// <summary>
    /// 指定ルートパスからの相対パスと拡張子除去済みファイル名を組み合わせた重複判定キーを生成します
    /// </summary>
    /// <param name="rootPath">走査基準フォルダパス</param>
    /// <param name="fullFilePath">デバイス上のフルファイルパス</param>
    /// <returns>正規化された相対パス基準キー</returns>
    public string BuildDeviceRelativeDuplicateKey(string rootPath, string fullFilePath)
        => DataTransferTrackKeyHelper.BuildDeviceRelativeDuplicateKey(rootPath, fullFilePath);

    /// <summary>
    /// トラックの転送先階層に対応する重複判定キーを生成します
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <param name="representativeArtist">所属アルバムの代表アーティスト名（省略可）</param>
    /// <param name="representativeAlbum">所属アルバム名（省略可）</param>
    /// <returns>相対パス基準の重複判定キー</returns>
    public string BuildExpectedTrackRelativeKey(
        Track track,
        string? representativeArtist = null,
        string? representativeAlbum = null)
        => DataTransferTrackKeyHelper.BuildExpectedTrackRelativeKey(track, representativeArtist, representativeAlbum);

    /// <summary>
    /// トラックの正規化済み転送先キーおよび旧配置互換キーを列挙します
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <param name="representativeArtist">所属アルバムの代表アーティスト名（省略可）</param>
    /// <param name="representativeAlbum">所属アルバム名（省略可）</param>
    /// <returns>照合対象となる相対パス基準キー一覧</returns>
    public IReadOnlyList<string> BuildExpectedTrackRelativeKeys(
        Track track,
        string? representativeArtist = null,
        string? representativeAlbum = null)
        => DataTransferTrackKeyHelper.BuildExpectedTrackRelativeKeys(track, representativeArtist, representativeAlbum);

    /// <summary>
    /// トラックの新配置および互換配置の候補フォルダ一覧を重複なく生成します
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <param name="representativeArtist">所属アルバムの代表アーティスト名（省略可）</param>
    /// <param name="representativeAlbum">所属アルバム名（省略可）</param>
    /// <returns>候補となる (アーティストフォルダ名, アルバムフォルダ名) の一覧</returns>
    public IReadOnlyList<(string ArtistFolder, string AlbumFolder)> BuildTrackCandidateDirectories(
        Track track,
        string? representativeArtist = null,
        string? representativeAlbum = null)
        => DataTransferTrackKeyHelper.BuildTrackCandidateDirectories(track, representativeArtist, representativeAlbum);

    /// <summary>
    /// 転送先フォルダ名に使用できるよう無効文字をアンダースコアへ置換し、末尾のピリオド・空白を除去して正規化します
    /// </summary>
    /// <param name="name">元のアーティスト名またはアルバム名</param>
    /// <returns>安全なフォルダ名（空になる場合は "Unknown"）</returns>
    public string SanitizeFolderName(string? name)
        => DataTransferTrackKeyHelper.SanitizeFolderName(name);

    /// <summary>
    /// 指定されたサニタイズモードに従ってフォルダ名を正規化します
    /// </summary>
    /// <param name="name">元のアーティスト名またはアルバム名</param>
    /// <param name="replaceInvalidWithUnderscore">無効文字をアンダースコアへ置換する場合は <see langword="true"/></param>
    /// <param name="trimTrailingDots">末尾ピリオド・空白を除去する場合は <see langword="true"/></param>
    /// <returns>正規化後のフォルダ名</returns>
    public string SanitizeFolderName(string? name, bool replaceInvalidWithUnderscore, bool trimTrailingDots)
        => DataTransferTrackKeyHelper.SanitizeFolderNameCore(name, replaceInvalidWithUnderscore, trimTrailingDots);

    // =========================================================================
    // UC-DEV-09: 機器ごとの既定フォルダ取得・設定／解除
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
            var folders = _settingsService.LoadSettings()?.DeviceDefaultTransferFolders;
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

        _settingsService?.UpdateSettings(settings =>
        {
            settings.DeviceDefaultTransferFolders[deviceKey] = folderPath;
        });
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

        _settingsService?.UpdateSettings(settings =>
        {
            if (settings.DeviceDefaultTransferFolders.Remove(deviceKey))
            {
                return;
            }

            string? matchedKey = settings.DeviceDefaultTransferFolders.Keys
                .FirstOrDefault(k => string.Equals(k, deviceKey, StringComparison.OrdinalIgnoreCase));
            if (matchedKey != null)
            {
                settings.DeviceDefaultTransferFolders.Remove(matchedKey);
            }
        });
    }

    /// <summary>
    /// 登録済み既定フォルダの有無および存在確認に基づき、初期遷移先ディレクトリパスを決定します
    /// </summary>
    /// <param name="deviceKey">機器識別子</param>
    /// <param name="fallbackRootPath">フォールバック先のルートパス</param>
    /// <param name="directoryExists">対象パスが存在するかを返す判定関数</param>
    /// <param name="fellBackToRoot">登録済みフォルダが存在せずルートへフォールバックした場合は <see langword="true"/></param>
    /// <returns>初期遷移先ディレクトリパス</returns>
    public string ResolveInitialDirectoryPath(
        string deviceKey,
        string fallbackRootPath,
        Func<string, bool> directoryExists,
        out bool fellBackToRoot)
    {
        ArgumentNullException.ThrowIfNull(directoryExists);
        fellBackToRoot = false;
        string savedPath = GetDefaultTransferFolder(deviceKey);
        if (string.IsNullOrWhiteSpace(savedPath))
        {
            return fallbackRootPath;
        }

        try
        {
            if (directoryExists(savedPath))
            {
                return savedPath;
            }
        }
        catch
        {
            // 存在確認に失敗した場合は安全にルートへフォールバック
        }

        fellBackToRoot = true;
        return fallbackRootPath;
    }

    /// <summary>
    /// 2 つのデバイスパスが区切り文字や末尾スラッシュの差異を吸収して同一であるかを判定します
    /// </summary>
    /// <param name="path1">比較対象パス 1</param>
    /// <param name="path2">比較対象パス 2</param>
    /// <returns>同一パスを表す場合は <see langword="true"/></returns>
    public bool AreDevicePathsEqual(string path1, string path2)
        => DataTransferTrackKeyHelper.AreDevicePathsEqual(path1, path2);

    // =========================================================================
    // UC-DEV-05, UC-DEV-06, UC-DEV-13, UC-DEV-15: フォーマット変換・LRC 同梱・転送実行
    // =========================================================================

    /// <summary>
    /// 現在の設定から音声フォーマット変換オプションを取得します
    /// </summary>
    /// <returns>音声フォーマット変換オプション</returns>
    public AudioTranscodeOptions GetCurrentTranscodeOptions()
    {
        return ResolveTransferOptions().TranscodeOptions;
    }

    /// <summary>
    /// 現在の設定から種別別 `.lrc` 歌詞ファイル同梱転送オプションを取得します
    /// </summary>
    /// <returns>種別別 `.lrc` 同梱転送オプション</returns>
    public LrcTransferOptions GetCurrentLrcTransferOptions()
    {
        return ResolveTransferOptions().LrcTransferOptions;
    }

    /// <summary>
    /// 選択されたトラックコレクションを 1 曲単位のエラーハンドリング・詳細進捗・キャンセル対応付きで順次転送し、結果サマリを返します
    /// </summary>
    /// <param name="tracks">転送対象トラックのコレクション</param>
    /// <param name="destinationFolder">転送先フォルダパス</param>
    /// <param name="progress">全体進捗通知（0.0〜1.0）</param>
    /// <param name="detailProgress">詳細進捗通知（件数・曲名・フェーズ）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>転送結果サマリ</returns>
    public async Task<TransferResultSummary> TransferTracksWithResultAsync(
        IEnumerable<Track> tracks,
        string destinationFolder,
        IProgress<double>? progress = null,
        IProgress<TransferProgressInfo>? detailProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tracks);

        var trackList = new List<Track>(tracks);
        if (trackList.Count == 0)
        {
            return new TransferResultSummary(0, 0);
        }

        int successCount = 0;
        var failedItems = new List<TransferFailedItem>();
        bool wasCancelled = false;
        int total = trackList.Count;

        var (transcodeOptions, lrcTransferOptions) = ResolveTransferOptions();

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
                    detailProgress?.Report(new TransferProgressInfo(i + 1, total, (double)i / total * 100.0, sourceFileName, phaseText));

                    using var prepared = await _audioTranscodeService.PrepareForTransferAsync(
                        sourceFilePath,
                        transcodeOptions,
                        cancellationToken);
                    transferredFileName = !string.IsNullOrWhiteSpace(prepared.TargetFileName)
                        ? prepared.TargetFileName
                        : Path.GetFileName(prepared.OutputFilePath);

                    detailProgress?.Report(new TransferProgressInfo(i + 1, total, (double)i / total * 100.0, transferredFileName, "コピー中..."));
                    success = await _dataTransferRepository.TransferTrackAsync(
                        prepared.OutputFilePath,
                        destinationFolder,
                        null,
                        cancellationToken);
                }
                else
                {
                    transferredFileName = sourceFileName;
                    detailProgress?.Report(new TransferProgressInfo(i + 1, total, (double)i / total * 100.0, transferredFileName, "コピー中..."));
                    success = await _dataTransferRepository.TransferTrackAsync(
                        sourceFilePath,
                        destinationFolder,
                        null,
                        cancellationToken);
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
                        destinationFolder,
                        lrcTransferOptions,
                        cancellationToken);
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
                Debug.WriteLine($"トラック {track.FilePath} の転送中にエラーが発生しました: {ex.Message}");
                failedItems.Add(new TransferFailedItem(displayTitle, sourceFileName, ex.Message));
            }

            double ratio = (double)(i + 1) / total;
            progress?.Report(ratio);
            detailProgress?.Report(new TransferProgressInfo(i + 1, total, ratio * 100.0, sourceFileName, "処理完了"));
        }

        return new TransferResultSummary(
            successCount: successCount,
            skippedCount: 0,
            failedItems: failedItems,
            wasCancelled: wasCancelled);
    }

    /// <summary>
    /// 指定された接続デバイス（リムーバブルドライブまたは MTP 機器）へ楽曲群を Artist\Album 階層で転送します。
    /// 重複スキップ・形式変換・一時ファイル自動削除・種別別 `.lrc` 同梱転送・1 曲単位エラーハンドリング・キャンセル時不完全ファイル削除・致命的切断検知を行います。
    /// </summary>
    /// <param name="targetDevice">転送先デバイスクライアント</param>
    /// <param name="tracksToTransfer">転送対象トラック一覧</param>
    /// <param name="pcAlbums">PC 側アルバム一覧（代表アーティスト解決・衝突回避用）</param>
    /// <param name="destinationFolder">転送先ルートフォルダパス</param>
    /// <param name="transcodeOptions">音声フォーマット変換オプション（省略時は現在設定から取得）</param>
    /// <param name="lrcTransferOptions">種別別 `.lrc` 同梱オプション（省略時は現在設定から取得）</param>
    /// <param name="progress">進捗通知（0〜100）</param>
    /// <param name="detailProgress">詳細進捗通知（件数・ファイル名・処理フェーズ）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>転送結果サマリ</returns>
    public Task<TransferResultSummary> TransferTracksToDeviceAsync(
        IDeviceStorageClient targetDevice,
        IReadOnlyList<Track> tracksToTransfer,
        IReadOnlyList<Album> pcAlbums,
        string destinationFolder,
        AudioTranscodeOptions? transcodeOptions = null,
        LrcTransferOptions? lrcTransferOptions = null,
        IProgress<double>? progress = null,
        IProgress<TransferProgressInfo>? detailProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(targetDevice);
        ArgumentNullException.ThrowIfNull(tracksToTransfer);

        var (resolvedTranscode, resolvedLrc) = ResolveTransferOptions();
        var effectiveTranscodeOptions = transcodeOptions ?? resolvedTranscode;
        var effectiveLrcOptions = lrcTransferOptions ?? resolvedLrc;
        var transcoder = _audioTranscodeService ?? PassthroughAudioTranscodeService.Instance;

        var albumsSnapshot = pcAlbums ?? Array.Empty<Album>();
        var fallbackIdentities = DataTransferTrackKeyHelper.BuildFallbackAlbumIdentitiesIfNeeded(albumsSnapshot);
        var primaryDirOwners = DataTransferTrackKeyHelper.BuildPrimaryDirectoryOwnerMap(albumsSnapshot, fallbackIdentities);
        var destinationMetadataByTrack = DataTransferTrackKeyHelper.BuildTrackDestinationMetadataMap(albumsSnapshot, tracksToTransfer, fallbackIdentities);

        return Task.Run(async () =>
        {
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
                    double missingPercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                    progress?.Report(missingPercent);
                    detailProgress?.Report(new TransferProgressInfo(processed, total, missingPercent, sourceFileName, "エラー（ファイル不在）"));
                    continue;
                }

                string? destPathForCleanup = null;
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

                    string artistDir = Path.Combine(destinationFolder, artist);
                    string targetDir = Path.Combine(artistDir, album);
                    string destPath = Path.Combine(targetDir, targetFileName);

                    if (CheckDeviceTrackAlreadyExists(targetDevice, destinationFolder, candidateDirs, expectedFileKey, directoryFileKeysCache))
                    {
                        skippedCount++;
                        processed++;
                        double skipPercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                        progress?.Report(skipPercent);
                        detailProgress?.Report(new TransferProgressInfo(processed, total, skipPercent, targetFileName, "スキップ中..."));
                        continue;
                    }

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
                        detailProgress?.Report(new TransferProgressInfo(currentDisplayIndex, total, preTrackPercent, sourceFileName, transcodePhase));
                    }

                    using var prepared = await transcoder.PrepareForTransferAsync(track.FilePath, effectiveTranscodeOptions, cancellationToken).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();

                    detailProgress?.Report(new TransferProgressInfo(currentDisplayIndex, total, preTrackPercent, targetFileName, "コピー中..."));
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
                    double donePercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                    progress?.Report(donePercent);
                    detailProgress?.Report(new TransferProgressInfo(processed, total, donePercent, targetFileName, "コピー中..."));

                    await TryTransferCompanionLrcToDeviceAsync(targetDevice, track.FilePath, destPath, effectiveLrcOptions, cancellationToken).ConfigureAwait(false);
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

                    Debug.WriteLine($"デバイスへのトラック転送に失敗しました ({track.FilePath}): {ex.Message}");
                    failedItems.Add(new TransferFailedItem(displayTitle, sourceFileName, ex.Message));
                    processed++;
                    double errPercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                    progress?.Report(errPercent);
                    detailProgress?.Report(new TransferProgressInfo(processed, total, errPercent, sourceFileName, "エラー"));

                    if (targetDevice.IsFatalTransferException(destinationFolder, ex))
                    {
                        wasAbortedByFatalError = true;
                        fatalErrorMessage = targetDevice.Kind == ConnectedDeviceKind.Mtp
                            ? $"MTP デバイスとの通信が切断されたため転送を中断しました: {ex.Message}"
                            : $"転送先ドライブまたはフォルダにアクセスできなくなったため転送を中断しました: {ex.Message}";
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
                fatalErrorMessage: fatalErrorMessage);
        });
    }

    // =========================================================================
    // UC-DEV-07: 機器内アルバム／楽曲スキャン・整列・削除
    // =========================================================================

    /// <summary>
    /// デバイス上のすべての楽曲トラック一覧を取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>デバイストラックのリスト</returns>
    public async Task<IReadOnlyList<DeviceTrack>> GetDeviceTracksAsync(CancellationToken cancellationToken = default)
    {
        return await _dataTransferRepository.GetDeviceTracksAsync(cancellationToken);
    }

    /// <summary>
    /// デバイス上のアルバムフォルダ一覧を取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>デバイスアルバムのリスト</returns>
    public async Task<IReadOnlyList<DeviceAlbum>> GetDeviceAlbumsAsync(CancellationToken cancellationToken = default)
    {
        return await _dataTransferRepository.GetDeviceAlbumsAsync(cancellationToken);
    }

    /// <summary>
    /// 指定された接続デバイスのベースパス配下を再帰スキャンし、アルバムおよび収録トラックを整列済み一覧として取得します
    /// </summary>
    /// <param name="deviceClient">対象デバイスクライアント</param>
    /// <param name="basePath">走査開始ディレクトリパス</param>
    /// <param name="pcAlbums">トラック番号参照用の PC 側アルバム一覧（任意）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>アーティスト・タイトル順に整列されたデバイスアルバム一覧</returns>
    public Task<IReadOnlyList<DeviceAlbum>> ScanDeviceAlbumsAsync(
        IDeviceStorageClient deviceClient,
        string basePath,
        IReadOnlyList<Album>? pcAlbums = null,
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

            ScanDeviceDirectoryRecursive(deviceClient, basePath, loadedAlbums, cancellationToken);
            DataTransferAlbumSortHelper.SortAlbumsTracks(loadedAlbums, pcAlbums);
            return loadedAlbums.OrderBy(a => a.Artist).ThenBy(a => a.Title).ToList();
        }, cancellationToken);
    }

    /// <summary>
    /// 複数のデバイスアルバムについて、PC 側トラック番号優先およびファイル名自然順で各アルバム内楽曲を一括整列します
    /// </summary>
    /// <param name="albums">整列対象のデバイスアルバム一覧</param>
    /// <param name="pcAlbums">PC 側ライブラリのアルバム一覧</param>
    public void SortDeviceAlbumsTracks(IEnumerable<DeviceAlbum>? albums, IReadOnlyList<Album>? pcAlbums)
        => DataTransferAlbumSortHelper.SortAlbumsTracks(albums, pcAlbums);

    /// <summary>
    /// 単一のデバイスアルバムについて、PC 側トラック番号優先およびファイル名自然順で収録楽曲を整列します
    /// </summary>
    /// <param name="album">整列対象のデバイスアルバム</param>
    /// <param name="pcAlbums">PC 側ライブラリのアルバム一覧</param>
    public void SortDeviceAlbumTracks(DeviceAlbum? album, IReadOnlyList<Album>? pcAlbums)
        => DataTransferAlbumSortHelper.SortAlbumTracks(album, pcAlbums);

    /// <summary>
    /// 文字列内の連続する ASCII 数字を数値昇順として比較する自然順比較を行います
    /// </summary>
    /// <param name="left">左辺文字列</param>
    /// <param name="right">右辺文字列</param>
    /// <returns>比較結果</returns>
    public int CompareNatural(string? left, string? right)
        => DataTransferAlbumSortHelper.CompareNatural(left, right);

    /// <summary>
    /// デバイス上の指定されたトラックを削除します
    /// </summary>
    /// <param name="deviceFilePath">削除対象ファイルパス</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>削除成功時は <see langword="true"/></returns>
    public async Task<bool> DeleteDeviceTrackAsync(string deviceFilePath, CancellationToken cancellationToken = default)
    {
        return await _dataTransferRepository.DeleteDeviceTrackAsync(deviceFilePath, cancellationToken);
    }

    /// <summary>
    /// 指定された接続デバイスクライアント上のトラックファイルを削除します
    /// </summary>
    /// <param name="deviceClient">対象デバイスクライアント</param>
    /// <param name="deviceFilePath">削除対象ファイルパス</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task DeleteDeviceTrackAsync(
        IDeviceStorageClient deviceClient,
        string deviceFilePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deviceClient);
        if (string.IsNullOrWhiteSpace(deviceFilePath))
        {
            return Task.CompletedTask;
        }

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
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

    /// <summary>
    /// 指定された接続デバイスクライアント上のアルバムフォルダ（および空になった親アーティストフォルダ）を削除します
    /// </summary>
    /// <param name="deviceClient">対象デバイスクライアント</param>
    /// <param name="album">削除対象のデバイスアルバム</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task DeleteDeviceAlbumAsync(
        IDeviceStorageClient deviceClient,
        DeviceAlbum album,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deviceClient);
        ArgumentNullException.ThrowIfNull(album);

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (deviceClient.Kind == ConnectedDeviceKind.FileSystem)
            {
                var albumPaths = album.Tracks.Select(t => Path.GetDirectoryName(t.Path)).Distinct().ToList();
                foreach (var path in albumPaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!string.IsNullOrEmpty(path) && deviceClient.DirectoryExists(path))
                    {
                        deviceClient.DeleteDirectory(path, recursive: true);
                    }

                    string? parentArtistPath = !string.IsNullOrEmpty(path) ? Path.GetDirectoryName(path) : null;
                    if (!string.IsNullOrEmpty(parentArtistPath)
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
                var albumPaths = album.Tracks.Select(t => DataTransferTrackKeyHelper.GetParentDirectory(t.Path)).Distinct().ToList();
                foreach (var path in albumPaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!string.IsNullOrEmpty(path))
                    {
                        deviceClient.DeleteDirectory(path, recursive: true);

                        string parentArtistPath = DataTransferTrackKeyHelper.GetParentDirectory(path);
                        if (!string.IsNullOrEmpty(parentArtistPath))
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
            }
        }, cancellationToken);
    }

    // =========================================================================
    // UC-DEV-14: 機器からの PC ライブラリ逆同期（取り込み）
    // =========================================================================

    /// <summary>
    /// デバイス上の指定されたトラックを PC 側の指定パスへダウンロード（逆転送）します
    /// </summary>
    /// <param name="deviceFilePath">デバイス上のファイルパス</param>
    /// <param name="destinationFilePath">PC 側の保存先ファイルパス</param>
    /// <param name="progress">進捗通知（0.0〜1.0）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>ダウンロード成功時は <see langword="true"/></returns>
    public async Task<bool> DownloadTrackFromDeviceAsync(
        string deviceFilePath,
        string destinationFilePath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await _dataTransferRepository.DownloadTrackFromDeviceAsync(
            deviceFilePath,
            destinationFilePath,
            progress,
            cancellationToken);
    }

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
                return new TransferResultSummary(
                    successCount: 0,
                    skippedCount: 0,
                    failedItems: failedItems,
                    wasAbortedByFatalError: true,
                    fatalErrorMessage: "MTP デバイスが接続されていません。",
                    operationLabel: "取り込み");
            }

            if (sourceDevice.Kind == ConnectedDeviceKind.FileSystem
                && !string.IsNullOrWhiteSpace(sourceRootPath)
                && !sourceDevice.DirectoryExists(sourceRootPath))
            {
                return new TransferResultSummary(
                    successCount: 0,
                    skippedCount: 0,
                    failedItems: failedItems,
                    wasAbortedByFatalError: true,
                    fatalErrorMessage: "接続ドライブまたは機器フォルダが見つかりません。",
                    operationLabel: "取り込み");
            }

            foreach (var (album, track) in items)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    wasCancelled = true;
                    break;
                }

                string fileName = ResolveImportFileName(track);
                string displayTitle = !string.IsNullOrWhiteSpace(track.Title) ? track.Title : fileName;
                int currentDisplayIndex = processed + 1;

                try
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (string.IsNullOrWhiteSpace(track.Path) || string.IsNullOrWhiteSpace(fileName))
                    {
                        failedItems.Add(new TransferFailedItem(displayTitle, fileName, "デバイス上のファイルパスが無効です。"));
                        processed++;
                        double invalidPercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                        detailProgress?.Report(new TransferProgressInfo(processed, total, invalidPercent, fileName, "エラー"));
                        continue;
                    }

                    string artistFolder = DataTransferTrackKeyHelper.SanitizeFolderName(ResolveImportArtistName(album, track));
                    string albumFolder = DataTransferTrackKeyHelper.SanitizeFolderName(ResolveImportAlbumName(album, track));
                    string targetDir = Path.Combine(destinationRoot, artistFolder, albumFolder);
                    string destPath = Path.Combine(targetDir, fileName);

                    string fullTargetDir = Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string fullDestPath = Path.GetFullPath(destPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (!DataTransferTrackKeyHelper.IsPathWithinDirectory(destPath, targetDir)
                        || string.Equals(fullDestPath, fullTargetDir, StringComparison.OrdinalIgnoreCase))
                    {
                        failedItems.Add(new TransferFailedItem(displayTitle, fileName, "保存先ファイルパスが無効です。"));
                        processed++;
                        double invalidDestPercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                        detailProgress?.Report(new TransferProgressInfo(processed, total, invalidDestPercent, fileName, "エラー"));
                        continue;
                    }

                    if (_fileSystemService.FileExists(destPath))
                    {
                        skippedCount++;
                        processed++;
                        double skipPercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                        detailProgress?.Report(new TransferProgressInfo(processed, total, skipPercent, fileName, "スキップ中..."));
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
                            double disconnectedPercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                            detailProgress?.Report(new TransferProgressInfo(processed, total, disconnectedPercent, fileName, "エラー"));
                            wasAbortedByFatalError = true;
                            fatalErrorMessage = "接続ドライブまたは機器フォルダにアクセスできなくなったため取り込みを中断しました。";
                            break;
                        }

                        failedItems.Add(new TransferFailedItem(displayTitle, fileName, "デバイス上のファイルが見つかりません。"));
                        processed++;
                        double missingPercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                        detailProgress?.Report(new TransferProgressInfo(processed, total, missingPercent, fileName, "エラー"));
                        continue;
                    }

                    await sourceDevice.DownloadFileAsync(track.Path, destPath, cancellationToken).ConfigureAwait(false);

                    successCount++;
                    processed++;
                    double donePercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                    detailProgress?.Report(new TransferProgressInfo(processed, total, donePercent, fileName, "取り込み中..."));
                }
                catch (OperationCanceledException)
                {
                    wasCancelled = true;
                    break;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"デバイス楽曲の逆転送に失敗しました ({track.Path}): {ex.Message}");
                    failedItems.Add(new TransferFailedItem(displayTitle, fileName, ex.Message));
                    processed++;
                    double errPercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                    detailProgress?.Report(new TransferProgressInfo(processed, total, errPercent, fileName, "エラー"));

                    if (sourceDevice.Kind == ConnectedDeviceKind.Mtp
                        && sourceDevice.IsFatalTransferException(sourceRootPath ?? string.Empty, ex))
                    {
                        wasAbortedByFatalError = true;
                        fatalErrorMessage = $"MTP デバイスとの通信が切断されたため取り込みを中断しました: {ex.Message}";
                        break;
                    }

                    if (sourceDevice.Kind == ConnectedDeviceKind.FileSystem
                        && (ex is DriveNotFoundException
                            || !_fileSystemService.DirectoryExists(destinationRoot)
                            || (!string.IsNullOrWhiteSpace(sourceRootPath) && !sourceDevice.DirectoryExists(sourceRootPath))))
                    {
                        wasAbortedByFatalError = true;
                        fatalErrorMessage = $"保存先フォルダまたは接続ドライブにアクセスできなくなったため取り込みを中断しました: {ex.Message}";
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

    /// <summary>
    /// 逆転送時の既定保存先フォルダ（最終ライブラリパス優先、未設定時はマイミュージック）を解決します
    /// </summary>
    /// <returns>既定の保存先フォルダパス（存在しない場合は <see langword="null"/>）</returns>
    public string? ResolveDefaultImportDirectory()
    {
        try
        {
            string? libraryPath = _settingsService?.LoadSettings()?.LastLibraryPath;
            if (!string.IsNullOrWhiteSpace(libraryPath) && _fileSystemService.DirectoryExists(libraryPath))
            {
                return libraryPath;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"既定の取り込み先ライブラリフォルダ取得に失敗しました: {ex.Message}");
        }

        string myMusic = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        return !string.IsNullOrWhiteSpace(myMusic) && _fileSystemService.DirectoryExists(myMusic) ? myMusic : null;
    }

    /// <summary>
    /// 指定された取り込み先フォルダが現在の PC ライブラリフォルダ配下に属するかどうかを判定します
    /// </summary>
    /// <param name="destinationRoot">取り込み先ルートフォルダパス</param>
    /// <returns>ライブラリフォルダ配下（または設定未注入時）である場合は <see langword="true"/></returns>
    public bool IsDestinationWithinLibrary(string destinationRoot)
    {
        if (_settingsService == null)
        {
            return true;
        }

        try
        {
            string? libraryPath = _settingsService.LoadSettings()?.LastLibraryPath;
            if (string.IsNullOrWhiteSpace(libraryPath))
            {
                return false;
            }

            return DataTransferTrackKeyHelper.IsPathWithinDirectory(destinationRoot, libraryPath);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"ライブラリフォルダ配下判定に失敗しました: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// デバイストラックから Windows ファイルシステムへ安全に保存可能なファイル名を解決します
    /// </summary>
    /// <param name="track">対象デバイストラック</param>
    /// <returns>サニタイズ済みファイル名（無効なパス・相対セグメントの場合は空文字列）</returns>
    public string ResolveImportFileName(DeviceTrack track)
    {
        if (track == null)
        {
            return string.Empty;
        }

        string raw = !string.IsNullOrWhiteSpace(track.Path)
            ? track.Path
            : (track.Title ?? string.Empty);

        string normalized = raw.Replace('/', '\\');
        if (string.IsNullOrWhiteSpace(normalized) || normalized.EndsWith('\\'))
        {
            return string.Empty;
        }

        int lastSep = normalized.LastIndexOf('\\');
        string segment = (lastSep >= 0 ? normalized[(lastSep + 1)..] : normalized).Trim();
        if (string.IsNullOrEmpty(segment) || segment == "." || segment == "..")
        {
            return string.Empty;
        }

        int dotIndex = segment.LastIndexOf('.');
        string rawBase = dotIndex > 0 ? segment[..dotIndex] : segment;
        string rawExt = dotIndex > 0 ? segment[dotIndex..] : string.Empty;

        string sanitizedBase = SanitizeSinglePathSegment(rawBase).TrimEnd(' ', '.');
        string sanitizedExt = string.IsNullOrEmpty(rawExt)
            ? string.Empty
            : "." + SanitizeSinglePathSegment(rawExt[1..]).TrimEnd(' ', '.');
        if (sanitizedExt == ".")
        {
            sanitizedExt = string.Empty;
        }

        string combined = (sanitizedBase + sanitizedExt).TrimEnd(' ', '.');
        if (string.IsNullOrEmpty(sanitizedBase)
            || string.IsNullOrEmpty(combined)
            || combined == "."
            || combined == "..")
        {
            return string.Empty;
        }

        return combined;
    }

    /// <summary>
    /// 指定された対象パスが基準ディレクトリ自体またはそのサブディレクトリ配下に属するかどうかを判定します
    /// </summary>
    /// <param name="targetPath">判定対象のパス</param>
    /// <param name="baseDirectory">基準ディレクトリパス</param>
    /// <returns>配下（または同一ディレクトリ）である場合は <see langword="true"/></returns>
    public bool IsPathWithinDirectory(string? targetPath, string? baseDirectory)
        => DataTransferTrackKeyHelper.IsPathWithinDirectory(targetPath, baseDirectory);

    // =========================================================================
    // 内部ヘルパー
    // =========================================================================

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
                    : DataTransferTrackKeyHelper.GetParentDirectory(path);
                string artistName = (!string.IsNullOrEmpty(parentDir) ? Path.GetFileName(parentDir) : null) ?? "Unknown Artist";

                var existingAlbum = loadedAlbums.FirstOrDefault(a => string.Equals(a.Title, albumName, StringComparison.OrdinalIgnoreCase));
                if (existingAlbum != null)
                {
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
            await _dataTransferRepository.TransferCompanionFileAsync(
                lrcSourceFilePath,
                destinationFolder,
                lrcDestinationFileName,
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"同梱 LRC ファイルの転送に失敗しました ({lrcSourceFilePath}): {ex.Message}");
        }
    }

    private (AudioTranscodeOptions TranscodeOptions, LrcTransferOptions LrcTransferOptions) ResolveTransferOptions()
    {
        if (_settingsService == null)
        {
            return (new AudioTranscodeOptions(), new LrcTransferOptions());
        }

        try
        {
            var settings = _settingsService.LoadSettings();
            if (settings == null)
            {
                return (new AudioTranscodeOptions(), new LrcTransferOptions());
            }

            var transcodeOptions = new AudioTranscodeOptions
            {
                ConvertMp4ToM4a = settings.ConvertMp4ToM4a,
                ConvertFlacToMp3 = settings.ConvertFlacToMp3
            };
            var lrcTransferOptions = LrcTransferOptions.FromSettings(settings);
            return (transcodeOptions, lrcTransferOptions);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"転送設定の読み込みに失敗したため既定値へフォールバックします: {ex.Message}");
            return (new AudioTranscodeOptions(), new LrcTransferOptions());
        }
    }

    private static string SanitizeSinglePathSegment(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        char[] invalidChars = Path.GetInvalidFileNameChars();
        return string.Create(value.Length, (value, invalidChars), static (span, state) =>
        {
            for (int i = 0; i < state.value.Length; i++)
            {
                char c = state.value[i];
                span[i] = Array.IndexOf(state.invalidChars, c) >= 0 || c == ':' ? '_' : c;
            }
        });
    }

    private static string ResolveImportArtistName(DeviceAlbum album, DeviceTrack track)
    {
        if (!string.IsNullOrWhiteSpace(album.Artist)
            && !string.Equals(album.Artist.Trim(), "Various Artists", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(album.Artist.Trim(), "Unknown Artist", StringComparison.OrdinalIgnoreCase))
        {
            return album.Artist.Trim();
        }

        string albumDir = DataTransferTrackKeyHelper.GetParentDirectory(track.Path);
        string artistDir = DataTransferTrackKeyHelper.GetParentDirectory(albumDir);
        string fromPath = !string.IsNullOrEmpty(artistDir) ? Path.GetFileName(artistDir) : string.Empty;
        if (!string.IsNullOrWhiteSpace(fromPath))
        {
            return fromPath;
        }

        if (!string.IsNullOrWhiteSpace(album.Artist))
        {
            return album.Artist.Trim();
        }

        return !string.IsNullOrWhiteSpace(track.Artist) ? track.Artist.Trim() : "Unknown Artist";
    }

    private static string ResolveImportAlbumName(DeviceAlbum album, DeviceTrack track)
    {
        if (!string.IsNullOrWhiteSpace(album.Title))
        {
            return album.Title.Trim();
        }

        string albumDir = DataTransferTrackKeyHelper.GetParentDirectory(track.Path);
        string fromPath = !string.IsNullOrEmpty(albumDir) ? Path.GetFileName(albumDir) : string.Empty;
        return !string.IsNullOrWhiteSpace(fromPath) ? fromPath : "Unknown Album";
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

    private sealed class FallbackLocalFileSystemService : IFileSystemService
    {
        public static readonly FallbackLocalFileSystemService Instance = new();

        public bool DirectoryExists(string? path) => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path);

        public bool FileExists(string? path) => !string.IsNullOrWhiteSpace(path) && File.Exists(path);

        public IEnumerable<string> EnumerateFiles(string path, string searchPattern = "*", SearchOption searchOption = SearchOption.TopDirectoryOnly)
            => Directory.EnumerateFiles(path, searchPattern, searchOption);

        public IEnumerable<string> EnumerateDirectories(string path, string searchPattern = "*", SearchOption searchOption = SearchOption.TopDirectoryOnly)
            => Directory.EnumerateDirectories(path, searchPattern, searchOption);

        public IEnumerable<string> EnumerateFileSystemEntries(string path) => Directory.EnumerateFileSystemEntries(path);

        public string[] GetFiles(string path) => Directory.GetFiles(path);

        public string[] GetDirectories(string path) => Directory.GetDirectories(path);

        public string? GetParentDirectory(string path) => Directory.GetParent(path)?.FullName;

        public void CreateDirectory(string path) => Directory.CreateDirectory(path);

        public void DeleteFile(string path) => File.Delete(path);

        public void DeleteDirectory(string path, bool recursive = false) => Directory.Delete(path, recursive);

        public void CopyFile(string sourceFileName, string destFileName, bool overwrite = false) => File.Copy(sourceFileName, destFileName, overwrite);

        public long GetFileLength(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return 0L;
            }

            try
            {
                var info = new FileInfo(path);
                return info.Exists ? info.Length : 0L;
            }
            catch
            {
                return 0L;
            }
        }

        public (DateTime LastWriteTimeUtc, long? FileSizeBytes) TryGetFileMetadata(string path)
        {
            try
            {
                var info = new FileInfo(path);
                return info.Exists ? (info.LastWriteTimeUtc, info.Length) : (DateTime.MinValue, null);
            }
            catch
            {
                return (DateTime.MinValue, null);
            }
        }
    }
}
