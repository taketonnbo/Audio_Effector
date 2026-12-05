using System;
using System.Collections.Generic;
using System.IO;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Entities.DataTransfer;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// デバイス内アルバムの楽曲順整列（PC 側トラック番号優先＋ファイル名自然順）を担当する内部ヘルパー
/// </summary>
internal static class DataTransferAlbumSortHelper
{
    /// <summary>
    /// 複数のデバイスアルバムについて収録楽曲を一括整列します
    /// </summary>
    /// <param name="albums">整列対象のデバイスアルバム一覧</param>
    /// <param name="pcAlbums">PC 側ライブラリのアルバム一覧</param>
    internal static void SortAlbumsTracks(IEnumerable<DeviceAlbum>? albums, IReadOnlyList<Album>? pcAlbums)
    {
        if (albums == null)
        {
            return;
        }

        var pcTrackIndex = PcAlbumTrackIndex.Create(pcAlbums);
        foreach (var album in albums)
        {
            SortAlbumTracksCore(album, pcTrackIndex);
        }
    }

    /// <summary>
    /// 単一のデバイスアルバムについて収録楽曲を整列します
    /// </summary>
    /// <param name="album">整列対象のデバイスアルバム</param>
    /// <param name="pcAlbums">PC 側ライブラリのアルバム一覧</param>
    internal static void SortAlbumTracks(DeviceAlbum? album, IReadOnlyList<Album>? pcAlbums)
    {
        if (album == null || album.Tracks == null || album.Tracks.Count <= 1)
        {
            return;
        }

        var pcTrackIndex = PcAlbumTrackIndex.Create(pcAlbums);
        SortAlbumTracksCore(album, pcTrackIndex);
    }

    /// <summary>
    /// 文字列内の連続する ASCII 数字を数値昇順として比較する自然順比較を行います
    /// </summary>
    /// <param name="left">左辺文字列</param>
    /// <param name="right">右辺文字列</param>
    /// <returns>比較結果</returns>
    internal static int CompareNatural(string? left, string? right)
        => NaturalStringComparer.Instance.Compare(left, right);

    private static void SortAlbumTracksCore(DeviceAlbum? album, PcAlbumTrackIndex? pcTrackIndex)
    {
        if (album == null || album.Tracks == null || album.Tracks.Count <= 1)
        {
            return;
        }

        int count = album.Tracks.Count;
        var keyedTracks = new KeyedDeviceTrack[count];
        for (int i = 0; i < count; i++)
        {
            var track = album.Tracks[i];
            uint trackNumber = 0;
            bool hasTrackNumber = track != null
                && pcTrackIndex != null
                && pcTrackIndex.TryGetTrackNumber(album, track, out trackNumber);

            keyedTracks[i] = new KeyedDeviceTrack(
                track,
                hasTrackNumber,
                trackNumber,
                track?.Title ?? string.Empty,
                track?.Path ?? string.Empty);
        }

        Array.Sort(keyedTracks, CompareKeyedTracks);

        bool orderChanged = false;
        for (int i = 0; i < count; i++)
        {
            if (!ReferenceEquals(album.Tracks[i], keyedTracks[i].Track))
            {
                orderChanged = true;
                break;
            }
        }

        if (!orderChanged)
        {
            return;
        }

        var sortedTracks = new List<DeviceTrack>(count);
        for (int i = 0; i < count; i++)
        {
            if (keyedTracks[i].Track != null)
            {
                sortedTracks.Add(keyedTracks[i].Track!);
            }
        }

        album.ReplaceTracks(sortedTracks);
    }

    private static int CompareKeyedTracks(KeyedDeviceTrack left, KeyedDeviceTrack right)
    {
        if (left.HasTrackNumber != right.HasTrackNumber)
        {
            return left.HasTrackNumber ? -1 : 1;
        }

        if (left.HasTrackNumber)
        {
            int trackNumberComparison = left.TrackNumber.CompareTo(right.TrackNumber);
            if (trackNumberComparison != 0)
            {
                return trackNumberComparison;
            }
        }

        int titleComparison = NaturalStringComparer.Instance.Compare(left.Title, right.Title);
        if (titleComparison != 0)
        {
            return titleComparison;
        }

        return NaturalStringComparer.Instance.Compare(left.Path, right.Path);
    }

    private readonly struct KeyedDeviceTrack
    {
        public KeyedDeviceTrack(DeviceTrack? track, bool hasTrackNumber, uint trackNumber, string title, string path)
        {
            Track = track;
            HasTrackNumber = hasTrackNumber;
            TrackNumber = trackNumber;
            Title = title;
            Path = path;
        }

        public DeviceTrack? Track { get; }

        public bool HasTrackNumber { get; }

        public uint TrackNumber { get; }

        public string Title { get; }

        public string Path { get; }
    }

    private sealed class PcAlbumTrackIndex
    {
        private static readonly (bool ReplaceInvalidWithUnderscore, bool TrimTrailingDots)[] DirectorySanitizeModes =
        {
            (true, true),
            (false, true),
            (true, false),
            (false, false)
        };

        private readonly Dictionary<ArtistTitleKey, TrackNumberLookup> _byArtistAndTitle = new(ArtistTitleKeyComparer.Instance);
        private readonly Dictionary<ArtistTitleKey, TrackNumberLookup> _byPerformerAndTitle = new(ArtistTitleKeyComparer.Instance);
        private readonly Dictionary<string, TrackNumberLookup> _byTitle = new(StringComparer.OrdinalIgnoreCase);

        public static PcAlbumTrackIndex? Create(IReadOnlyList<Album>? pcAlbums)
        {
            if (pcAlbums == null || pcAlbums.Count == 0)
            {
                return null;
            }

            var index = new PcAlbumTrackIndex();
            bool hasAnyTrack = false;

            foreach (var album in pcAlbums)
            {
                if (album == null)
                {
                    continue;
                }

                var titleKeys = BuildNormalizedFolderKeys(album.Title);
                if (titleKeys.Count == 0)
                {
                    continue;
                }

                var artistKeys = BuildNormalizedFolderKeys(album.Artist);

                foreach (var titleKey in titleKeys)
                {
                    foreach (var artistKey in artistKeys)
                    {
                        var pairKey = new ArtistTitleKey(artistKey, titleKey);
                        if (!index._byArtistAndTitle.ContainsKey(pairKey))
                        {
                            index._byArtistAndTitle[pairKey] = new TrackNumberLookup();
                        }
                    }
                }

                if (album.Tracks == null || album.Tracks.Count == 0)
                {
                    continue;
                }

                foreach (var track in album.Tracks)
                {
                    if (track == null || track.TrackNumber == 0 || string.IsNullOrWhiteSpace(track.FilePath))
                    {
                        continue;
                    }

                    hasAnyTrack = true;

                    foreach (var titleKey in titleKeys)
                    {
                        if (!index._byTitle.TryGetValue(titleKey, out var titleLookup))
                        {
                            titleLookup = new TrackNumberLookup();
                            index._byTitle[titleKey] = titleLookup;
                        }

                        titleLookup.Register(track);

                        foreach (var artistKey in artistKeys)
                        {
                            var pairKey = new ArtistTitleKey(artistKey, titleKey);
                            index._byArtistAndTitle[pairKey].Register(track);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(track.Artist)
                        && !string.Equals(track.Artist.Trim(), album.Artist?.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        var performerKeys = BuildNormalizedFolderKeys(track.Artist);
                        foreach (var titleKey in titleKeys)
                        {
                            foreach (var performerKey in performerKeys)
                            {
                                var performerPairKey = new ArtistTitleKey(performerKey, titleKey);
                                if (!index._byPerformerAndTitle.TryGetValue(performerPairKey, out var performerLookup))
                                {
                                    performerLookup = new TrackNumberLookup();
                                    index._byPerformerAndTitle[performerPairKey] = performerLookup;
                                }

                                performerLookup.Register(track);
                            }
                        }
                    }
                }
            }

            return hasAnyTrack ? index : null;
        }

        public bool TryGetTrackNumber(DeviceAlbum album, DeviceTrack track, out uint trackNumber)
        {
            trackNumber = 0;
            if (album == null || track == null || string.IsNullOrWhiteSpace(album.Title))
            {
                return false;
            }

            string trimmedTitle = album.Title.Trim();
            string trimmedArtist = album.Artist?.Trim() ?? string.Empty;

            if (!IsAmbiguousArtist(trimmedArtist))
            {
                var artistTitleKey = new ArtistTitleKey(trimmedArtist, trimmedTitle);

                if (_byArtistAndTitle.TryGetValue(artistTitleKey, out var pairLookup))
                {
                    return pairLookup.TryGetTrackNumber(track, out trackNumber);
                }

                if (_byPerformerAndTitle.TryGetValue(artistTitleKey, out var performerLookup))
                {
                    return performerLookup.TryGetTrackNumber(track, out trackNumber);
                }

                return false;
            }

            string trackArtist = ExtractParentArtistName(track.Path);
            if (!IsAmbiguousArtist(trackArtist))
            {
                var trackArtistKey = new ArtistTitleKey(trackArtist, trimmedTitle);
                if (_byArtistAndTitle.TryGetValue(trackArtistKey, out var trackPairLookup))
                {
                    return trackPairLookup.TryGetTrackNumber(track, out trackNumber);
                }

                if (_byPerformerAndTitle.TryGetValue(trackArtistKey, out var trackPerformerLookup))
                {
                    return trackPerformerLookup.TryGetTrackNumber(track, out trackNumber);
                }
            }

            if (_byTitle.TryGetValue(trimmedTitle, out var titleLookup)
                && titleLookup.TryGetTrackNumber(track, out trackNumber))
            {
                return true;
            }

            return false;
        }

        private static bool IsAmbiguousArtist(string? artist)
            => string.IsNullOrWhiteSpace(artist)
                || string.Equals(artist, "Unknown Artist", StringComparison.OrdinalIgnoreCase)
                || string.Equals(artist, "Various Artists", StringComparison.OrdinalIgnoreCase);

        private static string ExtractParentArtistName(string? trackPath)
        {
            if (string.IsNullOrWhiteSpace(trackPath))
            {
                return string.Empty;
            }

            string normalized = trackPath.Replace('/', '\\');
            string albumDir = DataTransferTrackKeyHelper.GetParentDirectory(normalized);
            if (string.IsNullOrEmpty(albumDir) || albumDir == @"\")
            {
                return string.Empty;
            }

            string artistDir = DataTransferTrackKeyHelper.GetParentDirectory(albumDir);
            if (string.IsNullOrEmpty(artistDir) || artistDir == @"\")
            {
                return string.Empty;
            }

            return Path.GetFileName(artistDir) ?? string.Empty;
        }

        private static List<string> BuildNormalizedFolderKeys(string? rawName)
        {
            var keys = new List<string>(DirectorySanitizeModes.Length + 1);
            if (string.IsNullOrWhiteSpace(rawName))
            {
                return keys;
            }

            string trimmed = rawName.Trim();
            AddUniqueKey(keys, trimmed);

            foreach (var (replaceInvalidWithUnderscore, trimTrailingDots) in DirectorySanitizeModes)
            {
                string sanitized = DataTransferTrackKeyHelper.SanitizeFolderNameCore(trimmed, replaceInvalidWithUnderscore, trimTrailingDots);
                AddUniqueKey(keys, sanitized);
            }

            return keys;
        }

        private static void AddUniqueKey(List<string> keys, string candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                return;
            }

            for (int i = 0; i < keys.Count; i++)
            {
                if (string.Equals(keys[i], candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            keys.Add(candidate);
        }

        private readonly struct ArtistTitleKey
        {
            public ArtistTitleKey(string artist, string title)
            {
                Artist = artist;
                Title = title;
            }

            public string Artist { get; }

            public string Title { get; }
        }

        private sealed class ArtistTitleKeyComparer : IEqualityComparer<ArtistTitleKey>
        {
            public static readonly ArtistTitleKeyComparer Instance = new();

            public bool Equals(ArtistTitleKey x, ArtistTitleKey y)
                => string.Equals(x.Artist, y.Artist, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(x.Title, y.Title, StringComparison.OrdinalIgnoreCase);

            public int GetHashCode(ArtistTitleKey obj)
                => HashCode.Combine(
                    StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Artist ?? string.Empty),
                    StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Title ?? string.Empty));
        }

        private sealed class TrackNumberLookup
        {
            private readonly Dictionary<string, uint> _byFileName = new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, uint> _byFileNameWithoutExtension = new(StringComparer.OrdinalIgnoreCase);

            public void Register(Track track)
            {
                string fileName = Path.GetFileName(track.FilePath);
                if (!string.IsNullOrWhiteSpace(fileName))
                {
                    RegisterKey(_byFileName, fileName, track.TrackNumber);
                }

                string fileNameWithoutExt = Path.GetFileNameWithoutExtension(track.FilePath);
                if (!string.IsNullOrWhiteSpace(fileNameWithoutExt))
                {
                    RegisterKey(_byFileNameWithoutExtension, fileNameWithoutExt, track.TrackNumber);
                }
            }

            public bool TryGetTrackNumber(DeviceTrack deviceTrack, out uint trackNumber)
            {
                trackNumber = 0;
                string candidateName = !string.IsNullOrWhiteSpace(deviceTrack.Title)
                    ? deviceTrack.Title
                    : Path.GetFileName(deviceTrack.Path ?? string.Empty);

                if (string.IsNullOrWhiteSpace(candidateName))
                {
                    return false;
                }

                if (_byFileName.TryGetValue(candidateName, out trackNumber))
                {
                    return true;
                }

                string nameWithoutExt = Path.GetFileNameWithoutExtension(candidateName);
                if (!string.IsNullOrWhiteSpace(nameWithoutExt)
                    && _byFileNameWithoutExtension.TryGetValue(nameWithoutExt, out trackNumber))
                {
                    return true;
                }

                return false;
            }

            private static void RegisterKey(Dictionary<string, uint> map, string key, uint trackNumber)
            {
                if (!map.TryGetValue(key, out uint existing) || trackNumber < existing)
                {
                    map[key] = trackNumber;
                }
            }
        }
    }

    private sealed class NaturalStringComparer : IComparer<string?>
    {
        public static readonly NaturalStringComparer Instance = new();

        public int Compare(string? x, string? y)
        {
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            if (x is null)
            {
                return -1;
            }

            if (y is null)
            {
                return 1;
            }

            int ix = 0;
            int iy = 0;
            int xLen = x.Length;
            int yLen = y.Length;

            while (ix < xLen && iy < yLen)
            {
                char cx = x[ix];
                char cy = y[iy];

                if (char.IsAsciiDigit(cx) && char.IsAsciiDigit(cy))
                {
                    int xEnd = ix;
                    while (xEnd < xLen && char.IsAsciiDigit(x[xEnd]))
                    {
                        xEnd++;
                    }

                    int yEnd = iy;
                    while (yEnd < yLen && char.IsAsciiDigit(y[yEnd]))
                    {
                        yEnd++;
                    }

                    int xNonZero = ix;
                    while (xNonZero < xEnd && x[xNonZero] == '0')
                    {
                        xNonZero++;
                    }

                    int yNonZero = iy;
                    while (yNonZero < yEnd && y[yNonZero] == '0')
                    {
                        yNonZero++;
                    }

                    int xSigLen = xEnd - xNonZero;
                    int ySigLen = yEnd - yNonZero;
                    if (xSigLen != ySigLen)
                    {
                        return xSigLen.CompareTo(ySigLen);
                    }

                    for (int k = 0; k < xSigLen; k++)
                    {
                        char dx = x[xNonZero + k];
                        char dy = y[yNonZero + k];
                        if (dx != dy)
                        {
                            return dx.CompareTo(dy);
                        }
                    }

                    ix = xEnd;
                    iy = yEnd;
                }
                else
                {
                    char ux = char.ToUpperInvariant(cx);
                    char uy = char.ToUpperInvariant(cy);
                    if (ux != uy)
                    {
                        return ux.CompareTo(uy);
                    }

                    ix++;
                    iy++;
                }
            }

            if (ix < xLen)
            {
                return 1;
            }

            if (iy < yLen)
            {
                return -1;
            }

            int fallback = StringComparer.OrdinalIgnoreCase.Compare(x, y);
            if (fallback != 0)
            {
                return fallback;
            }

            return StringComparer.Ordinal.Compare(x, y);
        }
    }
}
