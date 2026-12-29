using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Audio;
using NLog;

namespace AudioEffector.Infrastructure.Library;

/// <summary>
/// TagLibSharpを利用して音声ファイルのID3/FLACメタデータ解析およびカバーアート抽出を行うクラス
/// </summary>
public class TagLibMetadataExtractor : IMetadataExtractor
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private static readonly UTF8Encoding StrictUtf8Encoding = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly Encoding ShiftJisEncoding;
    private static readonly string[] RiffInfoAlbumTagIds = ["IPRD", "IALB"];
    private readonly IAudioContentHashCalculator _contentHashCalculator;
    private readonly IAppLogger? _logger;

    static TagLibMetadataExtractor()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        ShiftJisEncoding = Encoding.GetEncoding(932);
    }

    /// <summary>
    /// TagLibMetadataExtractor を初期化します
    /// </summary>
    /// <param name="contentHashCalculator">音声コンテンツハッシュ計算器（未指定時は既定実装）</param>
    /// <param name="logger">アプリケーションロガー（任意。未指定時は既定の NLog ロガーへ出力）</param>
    public TagLibMetadataExtractor(
        IAudioContentHashCalculator? contentHashCalculator = null,
        IAppLogger? logger = null)
    {
        _contentHashCalculator = contentHashCalculator ?? FastAudioContentHashCalculator.Instance;
        _logger = logger;
    }
    /// <summary>
    /// TagLibのタグ情報から表示・識別用の基本メタデータ（タイトル・アーティスト・アルバム・ジャンル）を統一ルールで抽出します。
    /// アルバム名が未設定の場合は、WAV の RIFF LIST/INFO チャンク（IPRD / IALB）からのフォールバック抽出を試みます。
    /// </summary>
    /// <param name="tag">TagLibのタグオブジェクト</param>
    /// <param name="filePath">音声ファイルパス（タイトル未設定時のフォールバックに使用）</param>
    /// <returns>抽出された基本メタデータのタプル</returns>
    public static (string Title, string Artist, string Album, string Genre) ExtractDisplayTags(TagLib.Tag? tag, string filePath)
    {
        string fallbackTitle = Path.GetFileNameWithoutExtension(filePath);
        if (string.IsNullOrWhiteSpace(fallbackTitle))
        {
            fallbackTitle = Path.GetFileName(filePath);
        }

        string title = !string.IsNullOrWhiteSpace(tag?.Title)
            ? tag.Title.Trim()
            : fallbackTitle;

        string artist = !string.IsNullOrWhiteSpace(tag?.FirstPerformer)
            ? tag.FirstPerformer.Trim()
            : (!string.IsNullOrWhiteSpace(tag?.FirstAlbumArtist) ? tag.FirstAlbumArtist.Trim() : "Unknown Artist");

        string album = !string.IsNullOrWhiteSpace(tag?.Album)
            ? tag.Album.Trim()
            : (ExtractRiffInfoAlbum(tag) ?? "Unknown Album");

        string genre = !string.IsNullOrWhiteSpace(tag?.FirstGenre)
            ? tag.FirstGenre.Trim()
            : string.Empty;

        return (title, artist, album, genre);
    }

    private static string? ExtractRiffInfoAlbum(TagLib.Tag? tag)
    {
        if (tag == null)
        {
            return null;
        }

        if (tag is TagLib.CombinedTag combinedTag)
        {
            foreach (TagLib.Tag? childTag in combinedTag.Tags)
            {
                string? album = ExtractRiffInfoAlbum(childTag);
                if (!string.IsNullOrWhiteSpace(album))
                {
                    return album;
                }
            }

            return null;
        }

        if (tag is not TagLib.Riff.InfoTag infoTag)
        {
            return null;
        }

        foreach (string tagId in RiffInfoAlbumTagIds)
        {
            TagLib.ByteVector key = TagLib.ByteVector.FromString(tagId, TagLib.StringType.Latin1);
            TagLib.ByteVectorCollection values = infoTag.GetValues(key);
            if (values == null)
            {
                continue;
            }

            foreach (TagLib.ByteVector? rawValue in values)
            {
                string? decoded = DecodeRiffInfoString(rawValue);
                if (!string.IsNullOrWhiteSpace(decoded))
                {
                    return decoded;
                }
            }
        }

        return null;
    }

    private static string? DecodeRiffInfoString(TagLib.ByteVector? rawValue)
    {
        if (rawValue == null || rawValue.Count == 0)
        {
            return null;
        }

        byte[] bytes = rawValue.Data;
        int length = bytes.Length;
        while (length > 0 && bytes[length - 1] == 0)
        {
            length--;
        }

        if (length == 0)
        {
            return null;
        }

        string text;
        try
        {
            text = StrictUtf8Encoding.GetString(bytes, 0, length);
        }
        catch (DecoderFallbackException)
        {
            text = ShiftJisEncoding.GetString(bytes, 0, length);
        }

        string trimmed = text.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>
    /// TagLibのタグ情報から作品単位のアルバムアーティスト名を抽出します。
    /// 明示的なAlbumArtistタグを優先し、未設定でもコンピレーションフラグが有効な場合は "Various Artists" を返します。
    /// </summary>
    /// <param name="tag">TagLibのタグオブジェクト</param>
    /// <returns>抽出されたアルバムアーティスト名（未設定時は空文字）</returns>
    public static string ExtractAlbumArtist(TagLib.Tag? tag)
    {
        if (!string.IsNullOrWhiteSpace(tag?.FirstAlbumArtist))
        {
            return tag.FirstAlbumArtist.Trim();
        }

        if (IsCompilationTag(tag))
        {
            return AlbumGroupingResolver.VariousArtistsName;
        }

        return string.Empty;
    }

    private static bool IsCompilationTag(TagLib.Tag? tag)
    {
        if (tag == null)
        {
            return false;
        }

        if (tag is TagLib.CombinedTag combinedTag)
        {
            return combinedTag.Tags.Any(IsCompilationTag);
        }

        if (tag is TagLib.Id3v2.Tag id3v2Tag && id3v2Tag.IsCompilation)
        {
            return true;
        }

        if (tag is TagLib.Mpeg4.AppleTag appleTag && appleTag.IsCompilation)
        {
            return true;
        }

        if (tag is TagLib.Ogg.XiphComment xiphComment)
        {
            string[] values = xiphComment.GetField("COMPILATION");
            if (values.Any(v => string.Equals(v?.Trim(), "1", StringComparison.Ordinal) ||
                                string.Equals(v?.Trim(), "true", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// TagLib の音声プロパティから音声コーデックの説明文字列一覧を抽出します
    /// </summary>
    /// <param name="properties">TagLib のプロパティ情報</param>
    /// <returns>抽出された音声コーデック説明一覧</returns>
    public static IReadOnlyList<string> ExtractAudioCodecDescriptions(TagLib.Properties? properties)
    {
        if (properties?.Codecs == null)
        {
            return Array.Empty<string>();
        }

        var descriptions = new List<string>();
        foreach (TagLib.ICodec? codec in properties.Codecs)
        {
            if (codec is TagLib.IAudioCodec audioCodec)
            {
                if (!string.IsNullOrWhiteSpace(audioCodec.Description))
                {
                    descriptions.Add(audioCodec.Description);
                }

                string typeName = codec.GetType().Name;
                if (!string.IsNullOrWhiteSpace(typeName))
                {
                    descriptions.Add(typeName);
                }
            }
        }

        return descriptions;
    }

    /// <summary>
    /// DSD ファイル（.dsf / .dff）からメタデータを同期的に抽出し、Track エンティティを生成します
    /// </summary>
    /// <param name="filePath">DSD ファイルパス</param>
    /// <returns>抽出に成功した場合は <see cref="Track"/>、DSD 以外または失敗時は null</returns>
    public static Track? TryExtractDsdMetadata(string filePath)
    {
        if (!DsdFormatParser.IsDsdExtension(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            DsdFileHeader header = DsdFormatParser.ParseHeader(stream);
            if (header.IsDstCompressed)
            {
                Logger.Warn($"未対応の DST 圧縮 DSD ファイルが検出されました（メタデータのみ安全にフォールバック抽出します）: {filePath}");
            }

            TagLib.Tag? id3Tag = DsdFormatParser.TryReadId3v2Tag(stream, header);
            var (title, artist, album, genre) = ExtractDisplayTags(id3Tag, filePath);
            string albumArtist = ExtractAlbumArtist(id3Tag);

            var audioPath = AudioPath.Create(filePath);
            AudioContentHash? contentHash = FastAudioContentHashCalculator.Instance.ComputeHash(audioPath);

            return new Track(
                id: TrackId.New(),
                filePath: audioPath,
                title: title,
                artist: artist,
                album: album,
                duration: header.Duration,
                year: id3Tag?.Year ?? 0,
                trackNumber: id3Tag?.Track ?? 0,
                bitrate: header.BitrateKbps,
                sampleRate: header.SampleRate,
                bitsPerSample: 1,
                format: header.FormatName,
                genre: genre,
                isFavorite: false,
                isLossless: true,
                isHiRes: true,
                albumArtist: albumArtist,
                contentHash: contentHash);
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "DSD メタデータの解析に失敗しました: {FilePath}", filePath);
            return null;
        }
    }

    /// <summary>
    /// DSD ファイル（.dsf / .dff）の埋め込み ID3v2 タグからカバーアート画像のバイト配列を同期的に抽出します
    /// </summary>
    /// <param name="filePath">DSD ファイルパス</param>
    /// <returns>画像のバイト配列（存在しない・失敗時は null）</returns>
    public static byte[]? TryExtractDsdAlbumArtBytes(string filePath)
    {
        if (!DsdFormatParser.IsDsdExtension(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            DsdFileHeader header = DsdFormatParser.ParseHeader(stream);
            TagLib.Tag? id3Tag = DsdFormatParser.TryReadId3v2Tag(stream, header);
            if (id3Tag?.Pictures != null && id3Tag.Pictures.Length > 0)
            {
                return id3Tag.Pictures[0].Data.Data;
            }
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "DSD カバーアートの抽出に失敗しました: {FilePath}", filePath);
        }

        return null;
    }

    /// <summary>
    /// 音声ファイルからメタデータを非同期で抽出し、Trackエンティティを生成します
    /// </summary>
    /// <param name="filePath">音声ファイルパス</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>生成されたTrackエンティティ（ファイルが存在しない・0バイトの空ファイル・読み込めない場合はnull）</returns>
    public Task<Track?> ExtractMetadataAsync(AudioPath filePath, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var fileInfo = new FileInfo(filePath.Value);
            if (!fileInfo.Exists)
            {
                return null;
            }

            if (fileInfo.Length == 0)
            {
                LogWarning($"0 バイトの破損または空の音声ファイルを検出したためメタデータ抽出をスキップしました (file={FormatSafeFileName(filePath.Value)})。");
                return null;
            }

            if (DsdFormatParser.IsDsdExtension(filePath.Value))
            {
                Track? dsdTrack = TryExtractDsdMetadata(filePath.Value);
                if (dsdTrack != null)
                {
                    if (!dsdTrack.ContentHash.HasValue)
                    {
                        dsdTrack.UpdateContentHash(_contentHashCalculator.ComputeHash(filePath));
                    }

                    return dsdTrack;
                }
            }

            AudioContentHash? contentHash = _contentHashCalculator.ComputeHash(filePath);

            try
            {
                using var tagFile = TagLib.File.Create(filePath.Value);

                var (title, artist, album, genre) = ExtractDisplayTags(tagFile.Tag, filePath.Value);
                string albumArtist = ExtractAlbumArtist(tagFile.Tag);

                TimeSpan duration = tagFile.Properties.Duration;
                uint year = tagFile.Tag.Year;
                uint trackNumber = tagFile.Tag.Track;
                int bitrate = tagFile.Properties.AudioBitrate;
                int sampleRate = tagFile.Properties.AudioSampleRate;
                int bitsPerSample = tagFile.Properties.BitsPerSample;

                // フォーマット・可逆圧縮・ハイレゾの統一判定（ドメイン層へ委譲）
                IReadOnlyList<string> codecDescriptions = ExtractAudioCodecDescriptions(tagFile.Properties);
                string format = AudioQualityClassifier.ResolveFormatName(filePath.Value, codecDescriptions);
                bool isLossless = AudioQualityClassifier.IsLossless(filePath.Value, codecDescriptions, format);
                bool isHiRes = AudioQualityClassifier.IsHiRes(sampleRate, bitsPerSample, format);

                var track = new Track(
                    id: TrackId.New(),
                    filePath: filePath,
                    title: title,
                    artist: artist,
                    album: album,
                    duration: duration,
                    year: year,
                    trackNumber: trackNumber,
                    bitrate: bitrate,
                    sampleRate: sampleRate,
                    bitsPerSample: bitsPerSample,
                    format: format,
                    genre: genre,
                    isFavorite: false,
                    isLossless: isLossless,
                    isHiRes: isHiRes,
                    albumArtist: albumArtist,
                    contentHash: contentHash);

                return track;
            }
            catch (Exception ex)
            {
                LogWarning(
                    $"音声ファイルのメタデータ解析に失敗したためファイル名ベースの情報へフォールバックします (file={FormatSafeFileName(filePath.Value)}, reason={ex.GetType().Name})。");

                // メタデータ読み込み失敗時はファイル名ベース＋拡張子解決フォーマットの最小限のTrackを生成
                string format = AudioQualityClassifier.ResolveFormatName(filePath.Value, Array.Empty<string>());
                return new Track(
                    id: TrackId.New(),
                    filePath: filePath,
                    title: filePath.FileName,
                    artist: "Unknown Artist",
                    album: "Unknown Album",
                    duration: TimeSpan.Zero,
                    format: format,
                    contentHash: contentHash);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// 音声ファイルに埋め込まれたカバーアート画像のバイト配列を非同期で抽出します
    /// </summary>
    /// <param name="filePath">音声ファイルパス</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>画像のバイト配列（画像が存在しない・読み込めない場合はnull）</returns>
    public Task<byte[]?> ExtractAlbumArtBytesAsync(AudioPath filePath, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            if (!File.Exists(filePath.Value))
            {
                return null;
            }

            if (DsdFormatParser.IsDsdExtension(filePath.Value))
            {
                return TryExtractDsdAlbumArtBytes(filePath.Value);
            }

            try
            {
                using var tagFile = TagLib.File.Create(filePath.Value);
                if (tagFile.Tag.Pictures.Length > 0)
                {
                    var picture = tagFile.Tag.Pictures[0];
                    return picture.Data.Data;
                }
            }
            catch
            {
                // 画像取得失敗時はnull
            }

            return null;
        }, cancellationToken);
    }

    private void LogWarning(string message)
    {
        if (_logger != null)
        {
            _logger.Warn(message);
        }
        else
        {
            Logger.Warn(message);
        }
    }

    private static string FormatSafeFileName(string filePath)
    {
        string fileName = Path.GetFileName(filePath);
        return string.IsNullOrWhiteSpace(fileName) ? "<unknown>" : fileName;
    }
}
