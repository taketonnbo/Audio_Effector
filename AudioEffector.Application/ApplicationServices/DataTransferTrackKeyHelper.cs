using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 機器転送におけるフォルダ名サニタイズ・転送先候補解決・重複判定インデックス構築を担当する内部ヘルパー
/// </summary>
internal static class DataTransferTrackKeyHelper
{
    private static readonly HashSet<char> InvalidFileNameChars = new(Path.GetInvalidFileNameChars());

    private static readonly (bool ReplaceInvalidWithUnderscore, bool TrimTrailingDots, bool IsCanonical)[] DirectorySanitizeModes =
    {
        (true, true, true),   // 新規則: 禁止文字 _ 置換 + 末尾ピリオド除去（正規新配置）
        (false, true, false), // 互換: 旧禁止文字除去 + 末尾ピリオド除去
        (true, false, false), // 互換: 禁止文字 _ 置換 + 旧末尾ピリオド保持
        (false, false, false) // 互換: 旧禁止文字除去 + 旧末尾ピリオド保持
    };

    private static IReadOnlySet<string> SupportedAudioExtensions => AudioPath.SupportedExtensions;

    /// <summary>
    /// 分類済みの転送先候補ディレクトリ情報を表します
    /// </summary>
    /// <param name="ArtistFolder">アーティストフォルダ名</param>
    /// <param name="AlbumFolder">アルバムフォルダ名</param>
    /// <param name="IsCanonical">新規則の正規配置かどうか</param>
    /// <param name="IsLegacyPerformer">旧曲別アーティスト配置かどうか</param>
    internal readonly record struct TrackCandidateDirectory(
        string ArtistFolder,
        string AlbumFolder,
        bool IsCanonical,
        bool IsLegacyPerformer)
    {
        /// <summary>
        /// ディレクトリ識別キーを取得します
        /// </summary>
        public string DirectoryKey => $"{ArtistFolder}\\{AlbumFolder}";
    }

    /// <summary>
    /// 正規配置および代表配置ディレクトリの所有者アルバムマップを表します
    /// </summary>
    /// <param name="CanonicalOwnersByDir">正規配置ディレクトリごとの所有者アルバム集合</param>
    /// <param name="RepresentativeOwnersByDir">代表配置ディレクトリごとの所有者アルバム集合</param>
    internal readonly record struct PrimaryDirectoryOwnerMaps(
        Dictionary<string, HashSet<Album>> CanonicalOwnersByDir,
        Dictionary<string, HashSet<Album>> RepresentativeOwnersByDir);

    /// <summary>
    /// トラックごとの転送先メタデータを表します
    /// </summary>
    /// <param name="OwnerAlbum">所属アルバム</param>
    /// <param name="RepresentativeArtist">代表アーティスト名</param>
    /// <param name="RepresentativeAlbum">代表アルバム名</param>
    internal readonly record struct TrackDestinationMetadata(
        Album? OwnerAlbum,
        string RepresentativeArtist,
        string RepresentativeAlbum);

    /// <summary>
    /// 重複判定用にファイルパスまたはファイル名から拡張子を除去・正規化したキーを生成します
    /// </summary>
    /// <param name="fileNameOrPath">ファイル名またはファイルパス</param>
    /// <returns>正規化キー</returns>
    internal static string NormalizeTrackDuplicateKey(string? fileNameOrPath)
    {
        if (string.IsNullOrWhiteSpace(fileNameOrPath))
        {
            return string.Empty;
        }

        string? nameWithoutExt = Path.GetFileNameWithoutExtension(fileNameOrPath);
        return string.IsNullOrWhiteSpace(nameWithoutExt) ? string.Empty : nameWithoutExt.Trim();
    }

    /// <summary>
    /// 指定ルートパスからの相対パスと拡張子除去済みファイル名を組み合わせた重複判定キーを生成します
    /// </summary>
    /// <param name="rootPath">走査基準フォルダパス</param>
    /// <param name="fullFilePath">フルファイルパス</param>
    /// <returns>相対パス基準の重複判定キー</returns>
    internal static string BuildDeviceRelativeDuplicateKey(string rootPath, string fullFilePath)
    {
        string fileKey = NormalizeTrackDuplicateKey(fullFilePath);
        if (string.IsNullOrEmpty(fileKey))
        {
            return string.Empty;
        }

        string normalizedRoot = (rootPath ?? string.Empty).Replace('/', '\\').TrimEnd('\\');
        string normalizedFull = (fullFilePath ?? string.Empty).Replace('/', '\\');
        string relativeDir = string.Empty;

        int lastSep = normalizedFull.LastIndexOf('\\');
        if (lastSep >= 0)
        {
            string fullDir = normalizedFull.Substring(0, lastSep).TrimEnd('\\');
            if (string.IsNullOrEmpty(normalizedRoot))
            {
                relativeDir = fullDir.TrimStart('\\');
            }
            else if (fullDir.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)
                && (fullDir.Length == normalizedRoot.Length || fullDir[normalizedRoot.Length] == '\\'))
            {
                relativeDir = fullDir.Substring(normalizedRoot.Length).TrimStart('\\');
            }
        }

        return string.IsNullOrEmpty(relativeDir) ? fileKey : $"{relativeDir}\\{fileKey}";
    }

    /// <summary>
    /// トラックの転送先階層に対応する重複判定キーを生成します
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <param name="representativeArtist">代表アーティスト名</param>
    /// <param name="representativeAlbum">代表アルバム名</param>
    /// <returns>重複判定キー</returns>
    internal static string BuildExpectedTrackRelativeKey(
        Track track,
        string? representativeArtist = null,
        string? representativeAlbum = null)
    {
        string fileKey = NormalizeTrackDuplicateKey(track.FilePath);
        if (string.IsNullOrEmpty(fileKey))
        {
            return string.Empty;
        }

        string effectiveArtist = ResolveEffectiveDestinationArtist(track, representativeArtist);
        string effectiveAlbum = ResolveEffectiveDestinationAlbum(track, representativeAlbum);
        string artist = SanitizeFolderName(effectiveArtist);
        string album = SanitizeFolderName(effectiveAlbum);
        return $"{artist}\\{album}\\{fileKey}";
    }

    /// <summary>
    /// トラックの正規化済み転送先キーおよび旧配置互換キーを列挙します
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <param name="representativeArtist">代表アーティスト名</param>
    /// <param name="representativeAlbum">代表アルバム名</param>
    /// <returns>重複判定キー一覧</returns>
    internal static IReadOnlyList<string> BuildExpectedTrackRelativeKeys(
        Track track,
        string? representativeArtist = null,
        string? representativeAlbum = null)
    {
        string fileKey = NormalizeTrackDuplicateKey(track.FilePath);
        if (string.IsNullOrEmpty(fileKey))
        {
            return Array.Empty<string>();
        }

        var candidateDirs = BuildTrackCandidateDirectories(track, representativeArtist, representativeAlbum);
        var keys = new List<string>(candidateDirs.Count);
        foreach (var (artistFolder, albumFolder) in candidateDirs)
        {
            keys.Add($"{artistFolder}\\{albumFolder}\\{fileKey}");
        }

        return keys;
    }

    /// <summary>
    /// トラックの新配置および互換配置の候補フォルダ一覧を生成します
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <param name="representativeArtist">代表アーティスト名</param>
    /// <param name="representativeAlbum">代表アルバム名</param>
    /// <returns>候補フォルダ一覧</returns>
    internal static IReadOnlyList<(string ArtistFolder, string AlbumFolder)> BuildTrackCandidateDirectories(
        Track track,
        string? representativeArtist = null,
        string? representativeAlbum = null)
    {
        var entries = BuildClassifiedTrackCandidateDirectories(track, representativeArtist, representativeAlbum);
        var result = new List<(string ArtistFolder, string AlbumFolder)>(entries.Count);
        foreach (var entry in entries)
        {
            result.Add((entry.ArtistFolder, entry.AlbumFolder));
        }

        return result;
    }

    /// <summary>
    /// フォルダ名を新規則でサニタイズします
    /// </summary>
    /// <param name="name">元のフォルダ名</param>
    /// <returns>サニタイズ済みフォルダ名</returns>
    internal static string SanitizeFolderName(string? name)
        => SanitizeFolderNameCore(name, replaceInvalidWithUnderscore: true, trimTrailingDots: true);

    /// <summary>
    /// 指定モードでフォルダ名をサニタイズします
    /// </summary>
    /// <param name="name">元のフォルダ名</param>
    /// <param name="replaceInvalidWithUnderscore">無効文字をアンダースコアへ置換する場合は <see langword="true"/></param>
    /// <param name="trimTrailingDots">末尾ピリオド・空白を除去する場合は <see langword="true"/></param>
    /// <returns>サニタイズ済みフォルダ名</returns>
    internal static string SanitizeFolderNameCore(string? name, bool replaceInvalidWithUnderscore, bool trimTrailingDots)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Unknown";
        }

        string trimmedInput = name.Trim();
        const int STACK_ALLOC_THRESHOLD = 256;
        Span<char> buffer = trimmedInput.Length <= STACK_ALLOC_THRESHOLD
            ? stackalloc char[trimmedInput.Length]
            : new char[trimmedInput.Length];

        int writeIndex = 0;
        if (replaceInvalidWithUnderscore)
        {
            for (int i = 0; i < trimmedInput.Length; i++)
            {
                char c = trimmedInput[i];
                buffer[writeIndex++] = InvalidFileNameChars.Contains(c) ? '_' : c;
            }
        }
        else
        {
            for (int i = 0; i < trimmedInput.Length; i++)
            {
                char c = trimmedInput[i];
                if (!InvalidFileNameChars.Contains(c))
                {
                    buffer[writeIndex++] = c;
                }
            }
        }

        string cleaned = new string(buffer.Slice(0, writeIndex).Trim());
        string withoutTrailingDots = TrimTrailingDotsAndWhitespace(cleaned);
        if (string.IsNullOrEmpty(withoutTrailingDots))
        {
            return "Unknown";
        }

        return trimTrailingDots ? withoutTrailingDots : cleaned;
    }

    /// <summary>
    /// 指定パスがデバイスのルートディレクトリ直下であるかを判定します
    /// </summary>
    /// <param name="kind">デバイス接続方式</param>
    /// <param name="rootPath">ルートパス</param>
    /// <param name="path">判定対象パス</param>
    /// <returns>ルート直下の場合は <see langword="true"/></returns>
    internal static bool IsDeviceRootPath(ConnectedDeviceKind kind, string? rootPath, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        string normalizedPath = path.Trim().TrimEnd('\\', '/');
        if (kind == ConnectedDeviceKind.Mtp)
        {
            return string.IsNullOrEmpty(normalizedPath);
        }

        string normalizedRoot = (rootPath ?? string.Empty).Trim().TrimEnd('\\', '/');
        return string.Equals(normalizedPath, normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 指定された転送先パスがルートパス配下または一致であるかを判定します
    /// </summary>
    /// <param name="destinationFolder">転送先パス</param>
    /// <param name="rootPath">ルートパス</param>
    /// <returns>配下または一致の場合は <see langword="true"/></returns>
    internal static bool IsDestinationWithinRootPath(string destinationFolder, string? rootPath)
    {
        if (string.IsNullOrWhiteSpace(destinationFolder) || string.IsNullOrWhiteSpace(rootPath))
        {
            return false;
        }

        string normalizedDestination = Path.TrimEndingDirectorySeparator(destinationFolder.Trim());
        string normalizedRoot = Path.TrimEndingDirectorySeparator(rootPath.Trim());
        if (string.Equals(normalizedDestination, normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (normalizedRoot.EndsWith(Path.DirectorySeparatorChar) || normalizedRoot.EndsWith(Path.AltDirectorySeparatorChar))
        {
            return normalizedDestination.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
        }

        return normalizedDestination.Length > normalizedRoot.Length
            && normalizedDestination.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)
            && (normalizedDestination[normalizedRoot.Length] == Path.DirectorySeparatorChar
                || normalizedDestination[normalizedRoot.Length] == Path.AltDirectorySeparatorChar);
    }

    /// <summary>
    /// 指定パスが基準ディレクトリ自体またはその配下に属するかを判定します
    /// </summary>
    /// <param name="targetPath">対象パス</param>
    /// <param name="baseDirectory">基準ディレクトリ</param>
    /// <returns>配下または一致の場合は <see langword="true"/></returns>
    internal static bool IsPathWithinDirectory(string? targetPath, string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(targetPath) || string.IsNullOrWhiteSpace(baseDirectory))
        {
            return false;
        }

        try
        {
            string fullTarget = Path.GetFullPath(targetPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string fullBase = Path.GetFullPath(baseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            if (string.Equals(fullTarget, fullBase, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string prefix = fullBase + Path.DirectorySeparatorChar;
            return fullTarget.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 2 つのデバイスパスが正規化後に同一であるかを判定します
    /// </summary>
    /// <param name="path1">パス 1</param>
    /// <param name="path2">パス 2</param>
    /// <returns>同一の場合は <see langword="true"/></returns>
    internal static bool AreDevicePathsEqual(string path1, string path2)
    {
        string norm1 = NormalizeComparableDevicePath(path1);
        string norm2 = NormalizeComparableDevicePath(path2);
        return string.Equals(norm1, norm2, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// デバイスパス文字列の親ディレクトリ部分を抽出します
    /// </summary>
    /// <param name="path">対象パス</param>
    /// <returns>親ディレクトリパス</returns>
    internal static string GetParentDirectory(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return string.Empty;
        }

        path = path.TrimEnd('\\');
        int index = path.LastIndexOf('\\');
        if (index > 0)
        {
            return path.Substring(0, index);
        }

        if (index == 0)
        {
            return @"\";
        }

        return string.Empty;
    }

    /// <summary>
    /// PC アルバム群から既知の転送先アーティスト／アルバムフォルダマップを構築します
    /// </summary>
    /// <param name="albums">対象アルバム一覧</param>
    /// <returns>既知フォルダマップ</returns>
    internal static Dictionary<string, HashSet<string>> CollectKnownTrackFolderTargets(IReadOnlyList<Album> albums)
    {
        var targets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var fallbackIdentities = BuildFallbackAlbumIdentitiesIfNeeded(albums);
        var primaryDirOwners = BuildPrimaryDirectoryOwnerMap(albums, fallbackIdentities);

        static void AddTarget(Dictionary<string, HashSet<string>> map, string artistFolder, string albumFolder)
        {
            if (string.IsNullOrWhiteSpace(artistFolder) || string.IsNullOrWhiteSpace(albumFolder))
            {
                return;
            }

            if (!map.TryGetValue(artistFolder, out var albumFolders))
            {
                albumFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                map[artistFolder] = albumFolders;
            }

            albumFolders.Add(albumFolder);
        }

        foreach (var album in albums)
        {
            if (album.Tracks == null)
            {
                continue;
            }

            foreach (var track in album.Tracks)
            {
                string repArtist = ResolveAlbumRepresentativeArtist(album, track, fallbackIdentities);
                string repAlbum = ResolveEffectiveDestinationAlbum(track, album.Title);
                foreach (var (artistFolder, albumFolder) in ResolveEffectiveCandidateDirectories(track, album, repArtist, repAlbum, primaryDirOwners))
                {
                    AddTarget(targets, artistFolder, albumFolder);
                }
            }
        }

        return targets;
    }

    /// <summary>
    /// デバイスクライアント上の音声ファイル重複判定インデックスを構築します
    /// </summary>
    /// <param name="client">対象デバイスクライアント</param>
    /// <param name="rootPath">走査基準パス</param>
    /// <param name="recursive">再帰走査する場合は <see langword="true"/></param>
    /// <param name="knownTargetFolders">非再帰時の既知フォルダマップ</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>重複判定キーセット</returns>
    internal static HashSet<string> BuildDeviceAudioIndex(
        IDeviceStorageClient client,
        string rootPath,
        bool recursive,
        IReadOnlyDictionary<string, HashSet<string>>? knownTargetFolders,
        CancellationToken cancellationToken)
    {
        var index = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (client == null || !client.IsConnected || string.IsNullOrWhiteSpace(rootPath))
        {
            return index;
        }

        if (client.Kind == ConnectedDeviceKind.FileSystem && !client.DirectoryExists(rootPath))
        {
            return index;
        }

        if (!recursive)
        {
            IndexDirectoryFiles(client, rootPath, rootPath, index, cancellationToken);
            if (knownTargetFolders != null && knownTargetFolders.Count > 0)
            {
                IndexKnownTargetFolders(client, rootPath, knownTargetFolders, index, cancellationToken);
            }

            return index;
        }

        var pendingDirs = new Stack<string>();
        pendingDirs.Push(rootPath);

        while (pendingDirs.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string dir = pendingDirs.Pop();

            IndexDirectoryFiles(client, rootPath, dir, index, cancellationToken);

            try
            {
                foreach (var subDir in client.GetDirectories(dir))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    pendingDirs.Push(subDir);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error enumerating subdirectories in {dir}: {ex.Message}");
            }
        }

        return index;
    }

    /// <summary>
    /// デバイスインデックスと PC アルバムを照合してデバイス既存トラック集合を返します
    /// </summary>
    /// <param name="albums">PC 側アルバム一覧</param>
    /// <param name="deviceFileKeys">デバイスファイルキーセット</param>
    /// <returns>デバイス既存トラック集合</returns>
    internal static HashSet<Track> EvaluateTracksOnDevice(
        IReadOnlyList<Album> albums,
        IReadOnlySet<string> deviceFileKeys)
    {
        var onDeviceTracks = new HashSet<Track>(ReferenceEqualityComparer.Instance);
        if (albums == null || albums.Count == 0 || deviceFileKeys == null || deviceFileKeys.Count == 0)
        {
            return onDeviceTracks;
        }

        var fallbackIdentities = BuildFallbackAlbumIdentitiesIfNeeded(albums);
        var primaryDirOwners = BuildPrimaryDirectoryOwnerMap(albums, fallbackIdentities);

        foreach (var album in albums)
        {
            if (album.Tracks == null)
            {
                continue;
            }

            foreach (var track in album.Tracks)
            {
                string fileKey = NormalizeTrackDuplicateKey(track.FilePath);
                if (string.IsNullOrEmpty(fileKey))
                {
                    continue;
                }

                bool matched = false;
                string repArtist = ResolveAlbumRepresentativeArtist(album, track, fallbackIdentities);
                string repAlbum = ResolveEffectiveDestinationAlbum(track, album.Title);
                foreach (var (artistFolder, albumFolder) in ResolveEffectiveCandidateDirectories(track, album, repArtist, repAlbum, primaryDirOwners))
                {
                    string relativeKey = $"{artistFolder}\\{albumFolder}\\{fileKey}";
                    if (deviceFileKeys.Contains(relativeKey))
                    {
                        matched = true;
                        break;
                    }
                }

                if (matched || deviceFileKeys.Contains(fileKey))
                {
                    onDeviceTracks.Add(track);
                }
            }
        }

        return onDeviceTracks;
    }

    /// <summary>
    /// アルバムアーティスト未設定アルバムの補完用アイデンティティマップを構築します
    /// </summary>
    /// <param name="albums">対象アルバム一覧</param>
    /// <returns>補完マップ（不要時は <see langword="null"/>）</returns>
    internal static IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity>? BuildFallbackAlbumIdentitiesIfNeeded(
        IReadOnlyList<Album> albums)
    {
        List<Track>? tracksNeedingResolution = null;
        foreach (var album in albums)
        {
            if (IsUnsetAlbumArtist(album.Artist)
                && album.Tracks != null
                && album.Tracks.Count > 0)
            {
                tracksNeedingResolution ??= new List<Track>();
                tracksNeedingResolution.AddRange(album.Tracks);
            }
        }

        return tracksNeedingResolution != null ? AlbumGroupingResolver.Resolve(tracksNeedingResolution) : null;
    }

    /// <summary>
    /// 正規配置および代表配置ディレクトリの所有者アルバムマップを構築します
    /// </summary>
    /// <param name="albums">対象アルバム一覧</param>
    /// <param name="fallbackIdentities">補完アイデンティティマップ</param>
    /// <returns>所有者マップ</returns>
    internal static PrimaryDirectoryOwnerMaps BuildPrimaryDirectoryOwnerMap(
        IReadOnlyList<Album> albums,
        IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity>? fallbackIdentities)
    {
        var canonicalOwnersByDir = new Dictionary<string, HashSet<Album>>(StringComparer.OrdinalIgnoreCase);
        var representativeOwnersByDir = new Dictionary<string, HashSet<Album>>(StringComparer.OrdinalIgnoreCase);

        static void RegisterOwner(
            Dictionary<string, HashSet<Album>> map,
            string artistFolder,
            string albumFolder,
            Album ownerAlbum)
        {
            if (string.IsNullOrWhiteSpace(artistFolder) || string.IsNullOrWhiteSpace(albumFolder))
            {
                return;
            }

            string dirKey = $"{artistFolder}\\{albumFolder}";
            if (!map.TryGetValue(dirKey, out var owners))
            {
                owners = new HashSet<Album>(ReferenceEqualityComparer.Instance);
                map[dirKey] = owners;
            }

            owners.Add(ownerAlbum);
        }

        void RegisterAlbumModes(string repArtist, string repAlbum, Album ownerAlbum)
        {
            foreach (var (replaceWithUnderscore, trimTrailingDots, isCanonical) in DirectorySanitizeModes)
            {
                string artistFolder = SanitizeFolderNameCore(repArtist, replaceWithUnderscore, trimTrailingDots);
                string albumFolder = SanitizeFolderNameCore(repAlbum, replaceWithUnderscore, trimTrailingDots);
                if (isCanonical)
                {
                    RegisterOwner(canonicalOwnersByDir, artistFolder, albumFolder, ownerAlbum);
                }

                RegisterOwner(representativeOwnersByDir, artistFolder, albumFolder, ownerAlbum);
            }
        }

        foreach (var album in albums)
        {
            if (album.Tracks == null || album.Tracks.Count == 0)
            {
                continue;
            }

            if (!IsUnsetAlbumArtist(album.Artist) && !IsUnsetAlbumTitle(album.Title))
            {
                RegisterAlbumModes(album.Artist.Trim(), album.Title.Trim(), album);
                continue;
            }

            foreach (var track in album.Tracks)
            {
                string repArtist = ResolveAlbumRepresentativeArtist(album, track, fallbackIdentities);
                string repAlbum = ResolveEffectiveDestinationAlbum(track, album.Title);
                RegisterAlbumModes(repArtist, repAlbum, album);
            }
        }

        return new PrimaryDirectoryOwnerMaps(canonicalOwnersByDir, representativeOwnersByDir);
    }

    /// <summary>
    /// 転送対象トラックごとの代表アーティスト・アルバムメタデータマップを構築します
    /// </summary>
    /// <param name="albums">PC 側アルバム一覧</param>
    /// <param name="tracksToTransfer">転送対象トラック一覧</param>
    /// <param name="fallbackIdentities">補完アイデンティティマップ</param>
    /// <returns>メタデータマップ</returns>
    internal static Dictionary<Track, TrackDestinationMetadata> BuildTrackDestinationMetadataMap(
        IReadOnlyList<Album> albums,
        IReadOnlyList<Track> tracksToTransfer,
        IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity>? fallbackIdentities)
    {
        var byReference = new Dictionary<Track, TrackDestinationMetadata>(ReferenceEqualityComparer.Instance);
        var byTrackId = new Dictionary<TrackId, TrackDestinationMetadata>();
        var byFilePath = new Dictionary<string, TrackDestinationMetadata>(StringComparer.OrdinalIgnoreCase);

        foreach (var album in albums)
        {
            if (album.Tracks == null)
            {
                continue;
            }

            foreach (var track in album.Tracks)
            {
                string repArtist = ResolveAlbumRepresentativeArtist(album, track, fallbackIdentities);
                string repAlbum = ResolveEffectiveDestinationAlbum(track, album.Title);
                var metadata = new TrackDestinationMetadata(album, repArtist, repAlbum);
                byReference.TryAdd(track, metadata);
                byTrackId.TryAdd(track.Id, metadata);
                if (!string.IsNullOrWhiteSpace(track.FilePath))
                {
                    byFilePath.TryAdd(track.FilePath, metadata);
                }
            }
        }

        var result = new Dictionary<Track, TrackDestinationMetadata>(ReferenceEqualityComparer.Instance);
        List<Track>? unmappedTracks = null;
        foreach (var track in tracksToTransfer)
        {
            if (byReference.TryGetValue(track, out var metadata)
                || byTrackId.TryGetValue(track.Id, out metadata)
                || (!string.IsNullOrWhiteSpace(track.FilePath) && byFilePath.TryGetValue(track.FilePath, out metadata)))
            {
                result.TryAdd(track, metadata);
            }
            else
            {
                unmappedTracks ??= new List<Track>();
                unmappedTracks.Add(track);
            }
        }

        if (unmappedTracks != null)
        {
            var resolved = AlbumGroupingResolver.Resolve(unmappedTracks);
            foreach (var track in unmappedTracks)
            {
                string repArtist = resolved.TryGetValue(track.Id, out var identity) && !string.IsNullOrWhiteSpace(identity.AlbumArtist)
                    ? identity.AlbumArtist
                    : ResolveEffectiveDestinationArtist(track, representativeArtist: null);
                result.TryAdd(track, new TrackDestinationMetadata(null, repArtist, track.Album));
            }
        }

        return result;
    }

    /// <summary>
    /// 別アルバム衝突を除外した実効転送先候補ディレクトリ一覧を解決します
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <param name="ownerAlbum">所属アルバム</param>
    /// <param name="representativeArtist">代表アーティスト名</param>
    /// <param name="representativeAlbum">代表アルバム名</param>
    /// <param name="primaryDirOwners">所有者マップ</param>
    /// <returns>候補ディレクトリ一覧</returns>
    internal static List<(string ArtistFolder, string AlbumFolder)> ResolveEffectiveCandidateDirectories(
        Track track,
        Album? ownerAlbum,
        string? representativeArtist,
        string? representativeAlbum,
        PrimaryDirectoryOwnerMaps? primaryDirOwners)
    {
        var classified = BuildClassifiedTrackCandidateDirectories(track, representativeArtist, representativeAlbum);
        var result = new List<(string ArtistFolder, string AlbumFolder)>(classified.Count);

        foreach (var candidate in classified)
        {
            if (!candidate.IsCanonical && primaryDirOwners.HasValue)
            {
                var maps = primaryDirOwners.Value;
                if (maps.CanonicalOwnersByDir.TryGetValue(candidate.DirectoryKey, out var canonicalOwners)
                    && IsOwnedByAnotherAlbum(canonicalOwners, ownerAlbum))
                {
                    continue;
                }

                if (candidate.IsLegacyPerformer
                    && maps.RepresentativeOwnersByDir.TryGetValue(candidate.DirectoryKey, out var repOwners)
                    && IsOwnedByAnotherAlbum(repOwners, ownerAlbum))
                {
                    continue;
                }
            }

            result.Add((candidate.ArtistFolder, candidate.AlbumFolder));
        }

        return result;
    }

    /// <summary>
    /// トラックの実効転送先アーティスト名を解決します
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <param name="representativeArtist">代表アーティスト名</param>
    /// <returns>実効アーティスト名</returns>
    internal static string ResolveEffectiveDestinationArtist(Track track, string? representativeArtist)
    {
        if (!string.IsNullOrWhiteSpace(representativeArtist))
        {
            return representativeArtist.Trim();
        }

        if (!string.IsNullOrWhiteSpace(track.AlbumArtist))
        {
            return track.AlbumArtist.Trim();
        }

        return track.Artist;
    }

    /// <summary>
    /// トラックの実効転送先アルバム名を解決します
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <param name="representativeAlbum">代表アルバム名</param>
    /// <returns>実効アルバム名</returns>
    internal static string ResolveEffectiveDestinationAlbum(Track track, string? representativeAlbum)
    {
        if (!IsUnsetAlbumTitle(representativeAlbum))
        {
            return representativeAlbum!.Trim();
        }

        if (!string.IsNullOrWhiteSpace(track.Album))
        {
            return track.Album.Trim();
        }

        return string.IsNullOrWhiteSpace(representativeAlbum) ? string.Empty : representativeAlbum.Trim();
    }

    private static string ResolveAlbumRepresentativeArtist(
        Album album,
        Track track,
        IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity>? fallbackIdentities)
    {
        if (!IsUnsetAlbumArtist(album.Artist))
        {
            return album.Artist.Trim();
        }

        if (fallbackIdentities != null && fallbackIdentities.TryGetValue(track.Id, out var identity) && !string.IsNullOrWhiteSpace(identity.AlbumArtist))
        {
            return identity.AlbumArtist;
        }

        return ResolveEffectiveDestinationArtist(track, representativeArtist: null);
    }

    private static bool IsUnsetAlbumArtist(string? artist) =>
        string.IsNullOrWhiteSpace(artist)
        || string.Equals(artist.Trim(), "Unknown Artist", StringComparison.OrdinalIgnoreCase);

    private static bool IsUnsetAlbumTitle(string? title) =>
        string.IsNullOrWhiteSpace(title)
        || string.Equals(title.Trim(), "Unknown Album", StringComparison.OrdinalIgnoreCase);

    private static List<TrackCandidateDirectory> BuildClassifiedTrackCandidateDirectories(
        Track track,
        string? representativeArtist,
        string? representativeAlbum)
    {
        var candidates = new List<TrackCandidateDirectory>(DirectorySanitizeModes.Length * 2);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddCandidate(string artistFolder, string albumFolder, bool isCanonical, bool isLegacyPerformer)
        {
            if (string.IsNullOrWhiteSpace(artistFolder) || string.IsNullOrWhiteSpace(albumFolder))
            {
                return;
            }

            string key = $"{artistFolder}\\{albumFolder}";
            if (seen.Add(key))
            {
                candidates.Add(new TrackCandidateDirectory(artistFolder, albumFolder, isCanonical, isLegacyPerformer));
            }
        }

        string effectiveArtist = ResolveEffectiveDestinationArtist(track, representativeArtist);
        string effectiveAlbum = ResolveEffectiveDestinationAlbum(track, representativeAlbum);

        foreach (var (replaceWithUnderscore, trimTrailingDots, isCanonical) in DirectorySanitizeModes)
        {
            AddCandidate(
                SanitizeFolderNameCore(effectiveArtist, replaceWithUnderscore, trimTrailingDots),
                SanitizeFolderNameCore(effectiveAlbum, replaceWithUnderscore, trimTrailingDots),
                isCanonical: isCanonical,
                isLegacyPerformer: false);
        }

        foreach (var (replaceWithUnderscore, trimTrailingDots, _) in DirectorySanitizeModes)
        {
            AddCandidate(
                SanitizeFolderNameCore(track.Artist, replaceWithUnderscore, trimTrailingDots),
                SanitizeFolderNameCore(track.Album, replaceWithUnderscore, trimTrailingDots),
                isCanonical: false,
                isLegacyPerformer: true);
        }

        return candidates;
    }

    private static bool IsOwnedByAnotherAlbum(HashSet<Album> owners, Album? currentAlbum)
    {
        if (currentAlbum == null)
        {
            return owners.Count > 0;
        }

        foreach (var owner in owners)
        {
            if (!ReferenceEquals(owner, currentAlbum))
            {
                return true;
            }
        }

        return false;
    }

    private static void IndexDirectoryFiles(
        IDeviceStorageClient client,
        string rootPath,
        string dir,
        HashSet<string> index,
        CancellationToken cancellationToken)
    {
        try
        {
            foreach (var file in client.GetFiles(dir))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string ext = Path.GetExtension(file);
                if (!SupportedAudioExtensions.Contains(ext))
                {
                    continue;
                }

                string key = BuildDeviceRelativeDuplicateKey(rootPath, file);
                if (!string.IsNullOrEmpty(key))
                {
                    index.Add(key);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error enumerating files in {dir}: {ex.Message}");
        }
    }

    private static void IndexKnownTargetFolders(
        IDeviceStorageClient client,
        string rootPath,
        IReadOnlyDictionary<string, HashSet<string>> knownTargetFolders,
        HashSet<string> index,
        CancellationToken cancellationToken)
    {
        try
        {
            foreach (var artistDir in client.GetDirectories(rootPath))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string artistFolderName = GetDirectoryLeafName(artistDir);
                if (!knownTargetFolders.TryGetValue(artistFolderName, out var expectedAlbums))
                {
                    continue;
                }

                try
                {
                    foreach (var albumDir in client.GetDirectories(artistDir))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        string albumFolderName = GetDirectoryLeafName(albumDir);
                        if (!expectedAlbums.Contains(albumFolderName))
                        {
                            continue;
                        }

                        IndexDirectoryFiles(client, rootPath, albumDir, index, cancellationToken);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Error enumerating known artist directory {artistDir}: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error enumerating root directories in {rootPath}: {ex.Message}");
        }
    }

    private static string GetDirectoryLeafName(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return string.Empty;
        }

        string trimmed = directoryPath.TrimEnd('\\', '/');
        return Path.GetFileName(trimmed);
    }

    private static string TrimTrailingDotsAndWhitespace(string value)
    {
        int end = value.Length;
        while (end > 0 && (value[end - 1] == '.' || char.IsWhiteSpace(value[end - 1])))
        {
            end--;
        }

        return end == value.Length ? value : value.Substring(0, end);
    }

    private static string NormalizeComparableDevicePath(string path)
    {
        string normalized = path.Trim().Replace('/', '\\');
        if (normalized == @"\")
        {
            return @"\";
        }

        return normalized.TrimEnd('\\');
    }
}
