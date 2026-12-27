using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Library;
using Moq;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Library;

/// <summary>
/// TagLibMetadataExtractorのメタデータ抽出およびカバーアート抽出を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class TagLibMetadataExtractorTests : IDisposable
{
    private readonly string _tempDirectory;

    public TagLibMetadataExtractorTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "AudioEffectorTests_TagLib", Guid.NewGuid().ToString());
        Directory.CreateDirectory(_tempDirectory);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
        }
        catch
        {
            // クリーンアップエラーは無視
        }
    }

    private string CreateDummyWavFile(string fileName, int sampleRate = 44100, short bitsPerSample = 16, short channels = 2)
    {
        string filePath = Path.Combine(_tempDirectory, fileName);
        using (var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write))
        using (var bw = new BinaryWriter(fs))
        {
            bw.Write("RIFF"u8.ToArray());
            bw.Write(36); // chunk size
            bw.Write("WAVE"u8.ToArray());
            bw.Write("fmt "u8.ToArray());
            bw.Write(16); // PCM subchunk size
            bw.Write((short)1); // AudioFormat PCM
            bw.Write(channels);
            bw.Write(sampleRate);
            int byteRate = sampleRate * channels * (bitsPerSample / 8);
            bw.Write(byteRate);
            short blockAlign = (short)(channels * (bitsPerSample / 8));
            bw.Write(blockAlign);
            bw.Write(bitsPerSample);
            bw.Write("data"u8.ToArray());
            bw.Write(0); // 0 bytes data
        }
        return filePath;
    }

    private string CreateDummyWavFileWithRiffInfo(
        string fileName,
        IReadOnlyDictionary<string, byte[]> infoTags,
        int sampleRate = 44100,
        short bitsPerSample = 16,
        short channels = 2)
    {
        byte[] subchunks;
        using (var subchunkStream = new MemoryStream())
        using (var subchunkWriter = new BinaryWriter(subchunkStream))
        {
            foreach ((string tagId, byte[] rawValue) in infoTags)
            {
                subchunkWriter.Write(Encoding.ASCII.GetBytes(tagId));
                subchunkWriter.Write(rawValue.Length);
                subchunkWriter.Write(rawValue);
                if (rawValue.Length % 2 == 1)
                {
                    subchunkWriter.Write((byte)0);
                }
            }

            subchunks = subchunkStream.ToArray();
        }

        int listPayloadSize = 4 + subchunks.Length; // "INFO" + subchunks
        int riffChunkSize = 36 + 8 + listPayloadSize;

        string filePath = Path.Combine(_tempDirectory, fileName);
        using (var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write))
        using (var bw = new BinaryWriter(fs))
        {
            bw.Write("RIFF"u8.ToArray());
            bw.Write(riffChunkSize);
            bw.Write("WAVE"u8.ToArray());
            bw.Write("fmt "u8.ToArray());
            bw.Write(16); // PCM subchunk size
            bw.Write((short)1); // AudioFormat PCM
            bw.Write(channels);
            bw.Write(sampleRate);
            int byteRate = sampleRate * channels * (bitsPerSample / 8);
            bw.Write(byteRate);
            short blockAlign = (short)(channels * (bitsPerSample / 8));
            bw.Write(blockAlign);
            bw.Write(bitsPerSample);
            bw.Write("data"u8.ToArray());
            bw.Write(0); // 0 bytes data
            bw.Write("LIST"u8.ToArray());
            bw.Write(listPayloadSize);
            bw.Write("INFO"u8.ToArray());
            bw.Write(subchunks);
        }

        return filePath;
    }

    private static byte[] EncodeNullTerminated(string text, Encoding encoding)
    {
        byte[] encoded = encoding.GetBytes(text);
        var result = new byte[encoded.Length + 1];
        Array.Copy(encoded, result, encoded.Length);
        return result;
    }

    /// <summary>
    /// 存在しないファイルパスを指定した場合、nullを返すかを検証します。
    /// </summary>
    [Fact]
    public async Task ExtractMetadataAsync_存在しないファイルパス指定_nullを返すこと()
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        var nonExistentPath = AudioPath.Create(Path.Combine(_tempDirectory, "not_exist.mp3"));

        // Act
        var actual = await sut.ExtractMetadataAsync(nonExistentPath);

        // Assert
        Assert.Null(actual);
    }

    /// <summary>
    /// 破損ファイルまたはタグなしのダミーファイルを指定した場合、例外をスローせずファイル名ベースの最小限Trackを返すかを検証します。
    /// </summary>
    [Fact]
    public async Task ExtractMetadataAsync_破損ファイル指定_ファイル名ベースの最小限Trackを返すこと()
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        string corruptedFilePath = Path.Combine(_tempDirectory, "corrupted.mp3");
        await File.WriteAllBytesAsync(corruptedFilePath, [0x00, 0xFF, 0xAA, 0x55]); // 不正なバイナリ

        // Act
        var actual = await sut.ExtractMetadataAsync(AudioPath.Create(corruptedFilePath));

        // Assert
        Assert.NotNull(actual);
        Assert.Equal("corrupted.mp3", actual.Title);
        Assert.Equal("Unknown Artist", actual.Artist);
        Assert.Equal("Unknown Album", actual.Album);
        Assert.Equal(TimeSpan.Zero, actual.Duration);
        Assert.Equal("MP3", actual.Format);
    }

    /// <summary>
    /// 0 バイトの空ファイルを指定した場合、例外をスローせず null を返すかを検証します。
    /// </summary>
    [Theory]
    [InlineData("corrupted_zero_byte.wav")]
    [InlineData("corrupted_zero_byte.mp3")]
    [InlineData("corrupted_zero_byte.dsf")]
    public async Task ExtractMetadataAsync_0バイト空ファイル指定_nullを返すこと(string fileName)
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        string emptyFilePath = Path.Combine(_tempDirectory, fileName);
        await File.WriteAllBytesAsync(emptyFilePath, Array.Empty<byte>());

        // Act
        var actual = await sut.ExtractMetadataAsync(AudioPath.Create(emptyFilePath));

        // Assert
        Assert.Null(actual);
    }

    /// <summary>
    /// 1 バイト以上の破損／タグ解析失敗ファイルを指定した場合、拡張子から解決した正しい形式名でフォールバック Track を返すかを検証します。
    /// </summary>
    [Theory]
    [InlineData("corrupted.wav", "WAV")]
    [InlineData("corrupted.flac", "FLAC")]
    [InlineData("corrupted.aif", "AIFF")]
    [InlineData("corrupted.mp3", "MP3")]
    public async Task ExtractMetadataAsync_1バイト以上の破損ファイル指定_拡張子に応じた正しい形式でフォールバックされること(
        string fileName,
        string expectedFormat)
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        string corruptedFilePath = Path.Combine(_tempDirectory, fileName);
        await File.WriteAllBytesAsync(corruptedFilePath, [0x00, 0xFF, 0xAA, 0x55]);

        // Act
        var actual = await sut.ExtractMetadataAsync(AudioPath.Create(corruptedFilePath));

        // Assert
        Assert.NotNull(actual);
        Assert.Equal(fileName, actual.Title);
        Assert.Equal("Unknown Artist", actual.Artist);
        Assert.Equal("Unknown Album", actual.Album);
        Assert.Equal(TimeSpan.Zero, actual.Duration);
        Assert.Equal(expectedFormat, actual.Format);
        Assert.False(actual.IsLossless);
        Assert.False(actual.IsHiRes);
    }

    /// <summary>
    /// 存在しないファイルパスを指定した場合、ExtractAlbumArtBytesAsyncがnullを返すかを検証します。
    /// </summary>
    [Fact]
    public async Task ExtractAlbumArtBytesAsync_存在しないファイルパス指定_nullを返すこと()
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        var nonExistentPath = AudioPath.Create(Path.Combine(_tempDirectory, "no_art.mp3"));

        // Act
        var actual = await sut.ExtractAlbumArtBytesAsync(nonExistentPath);

        // Assert
        Assert.Null(actual);
    }

    /// <summary>
    /// カバーアートを含まない音声ファイルを指定した場合、nullを返すかを検証します。
    /// </summary>
    [Fact]
    public async Task ExtractAlbumArtBytesAsync_画像を含まないファイル指定_nullを返すこと()
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        string wavPath = CreateDummyWavFile("simple.wav");

        // Act
        var actual = await sut.ExtractAlbumArtBytesAsync(AudioPath.Create(wavPath));

        // Assert
        Assert.Null(actual);
    }

    /// <summary>
    /// 有効なWAVファイルからサンプリングレートやビット深度などのフォーマットメタデータが正しく抽出されるかを検証します。
    /// </summary>
    [Fact]
    public async Task ExtractMetadataAsync_有効なWAV音声ファイル_各種メタデータが正しく抽出されること()
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        string wavPath = CreateDummyWavFile("track_44k.wav", sampleRate: 44100, bitsPerSample: 16);

        // Act
        var actual = await sut.ExtractMetadataAsync(AudioPath.Create(wavPath));

        // Assert
        Assert.NotNull(actual);
        Assert.Equal(44100, actual.SampleRate);
        Assert.Equal(16, actual.BitsPerSample);
        Assert.Equal("WAV", actual.Format);
        Assert.True(actual.IsLossless);
        Assert.False(actual.IsHiRes);
    }

    /// <summary>
    /// 96kHzまたは24bitのハイレゾ音源を指定した際、IsHiResがtrueと判定されるかを検証します。
    /// </summary>
    [Theory]
    [InlineData(96000, 16, true)]
    [InlineData(44100, 24, true)]
    [InlineData(192000, 24, true)]
    [InlineData(44100, 16, false)]
    public async Task ExtractMetadataAsync_ハイレゾ音源判定_期待されるIsHiRes判定結果を返すこと(int sampleRate, short bitsPerSample, bool expectedHiRes)
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        string wavPath = CreateDummyWavFile($"hires_{sampleRate}_{bitsPerSample}.wav", sampleRate: sampleRate, bitsPerSample: bitsPerSample);

        // Act
        var actual = await sut.ExtractMetadataAsync(AudioPath.Create(wavPath));

        // Assert
        Assert.NotNull(actual);
        Assert.Equal(expectedHiRes, actual.IsHiRes);
    }

    /// <summary>
    /// 可逆圧縮フォーマット（WAV）の場合、IsLosslessがtrueと判定されるかを検証します。
    /// </summary>
    [Fact]
    public async Task ExtractMetadataAsync_可逆圧縮音源_IsLosslessがtrueと判定されること()
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        string wavPath = CreateDummyWavFile("lossless.wav");

        // Act
        var actual = await sut.ExtractMetadataAsync(AudioPath.Create(wavPath));

        // Assert
        Assert.NotNull(actual);
        Assert.True(actual.IsLossless);
    }

    /// <summary>
    /// カバーアートが埋め込まれたファイルから、画像のバイト配列が正しく抽出されるかを検証します。
    /// </summary>
    [Fact]
    public async Task ExtractAlbumArtBytesAsync_カバーアートが埋め込まれたファイル_画像のバイト配列が抽出されること()
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        string wavPath = CreateDummyWavFile("with_art.wav");
        byte[] expectedPictureBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

        // TagLibでID3v2タグおよびカバーアートを付与
        using (var tagFile = TagLib.File.Create(wavPath))
        {
            var picture = new TagLib.Picture(new TagLib.ByteVector(expectedPictureBytes))
            {
                Type = TagLib.PictureType.FrontCover,
                MimeType = "image/png",
                Description = "Cover Image"
            };
            tagFile.Tag.Pictures = new TagLib.IPicture[] { picture };
            tagFile.Save();
        }

        // Act
        var actual = await sut.ExtractAlbumArtBytesAsync(AudioPath.Create(wavPath));

        // Assert
        Assert.NotNull(actual);
        Assert.Equal(expectedPictureBytes, actual);
    }

    /// <summary>
    /// 88.2kHz / 16bit の WAV ファイルが統一 Hi-Res 基準（SampleRate > 48000）で IsHiRes = true と判定されることを検証します。
    /// </summary>
    [Fact]
    public async Task ExtractMetadataAsync_88200Hz16bitのWAV_統一HiRes基準でTrueとなること()
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        string wavPath = CreateDummyWavFile("hires_88k.wav", sampleRate: 88200, bitsPerSample: 16);

        // Act
        var actual = await sut.ExtractMetadataAsync(AudioPath.Create(wavPath));

        // Assert
        Assert.NotNull(actual);
        Assert.True(actual.IsLossless);
        Assert.True(actual.IsHiRes);
    }

    /// <summary>
    /// TagLib.Properties.Codecs からのコーデック説明抽出と ALAC / AAC / WMA Lossless 判別が正しく機能することを検証します。
    /// </summary>
    [Theory]
    [InlineData("song.m4a", "Apple Lossless Audio Codec", "ALAC", true)]
    [InlineData("song.m4a", "MPEG-4 Audio (mp4a)", "M4A", false)]
    [InlineData("song.wma", "Windows Media Audio 9 Lossless", "WMA Lossless", true)]
    [InlineData("song.wma", "Windows Media Audio 9", "WMA", false)]
    public void ExtractAudioCodecDescriptions_モックコーデック情報_ALACとWMALosslessを正しく識別できること(
        string fileName,
        string codecDescription,
        string expectedFormat,
        bool expectedLossless)
    {
        // Arrange
        var properties = new TagLib.Properties(TimeSpan.FromSeconds(10), new FakeAudioCodec(codecDescription));

        // Act
        var descriptions = TagLibMetadataExtractor.ExtractAudioCodecDescriptions(properties);
        string actualFormat = AudioEffector.Domain.Services.AudioQualityClassifier.ResolveFormatName(fileName, descriptions);
        bool actualLossless = AudioEffector.Domain.Services.AudioQualityClassifier.IsLossless(fileName, descriptions, actualFormat);

        // Assert
        Assert.Contains(codecDescription, descriptions);
        Assert.Equal(expectedFormat, actualFormat);
        Assert.Equal(expectedLossless, actualLossless);
    }

    /// <summary>
    /// LibraryApplicationService.SupportedAudioExtensions が AudioPath.SupportedExtensions と同一参照・完全一致することを検証します。
    /// </summary>
    [Fact]
    public void SupportedAudioExtensions_Application層とDomain層の拡張子定義が一致すること()
    {
        // Arrange & Act
        var appExtensions = AudioEffector.Application.ApplicationServices.LibraryApplicationService.SupportedAudioExtensions;

        // Assert
        Assert.Same(AudioPath.SupportedExtensions, appExtensions);
        Assert.Contains(".aif", appExtensions);
        Assert.Contains(".opus", appExtensions);
        Assert.Contains(".dsf", appExtensions);
        Assert.Contains(".dff", appExtensions);
    }

    /// <summary>
    /// RIFF LIST/INFO チャンクの IPRD に英字アルバム名を持つ WAV ファイルから、タイトル・アーティスト・アルバム名が正しく抽出されることを検証します。
    /// </summary>
    [Fact]
    public async Task ExtractMetadataAsync_RIFFInfoのIPRDを持つWAVファイル_英字アルバム名が抽出されること()
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        string wavPath = CreateDummyWavFileWithRiffInfo(
            "album_alpha.wav",
            new Dictionary<string, byte[]>
            {
                ["INAM"] = EncodeNullTerminated("Sine 440Hz", Encoding.UTF8),
                ["IART"] = EncodeNullTerminated("System Test Artist", Encoding.UTF8),
                ["IPRD"] = EncodeNullTerminated("Album Alpha", Encoding.UTF8)
            });

        // Act
        var actual = await sut.ExtractMetadataAsync(AudioPath.Create(wavPath));

        // Assert
        Assert.NotNull(actual);
        Assert.Equal("Sine 440Hz", actual.Title);
        Assert.Equal("System Test Artist", actual.Artist);
        Assert.Equal("Album Alpha", actual.Album);
    }

    /// <summary>
    /// RIFF LIST/INFO チャンクの IPRD に日本語アルバム名（UTF-8）を持つ WAV ファイルから、文字化けせず抽出されることを検証します。
    /// </summary>
    [Fact]
    public async Task ExtractMetadataAsync_RIFFInfoの日本語UTF8IPRDを持つWAVファイル_文字化けなくアルバム名が抽出されること()
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        string wavPath = CreateDummyWavFileWithRiffInfo(
            "album_beta_utf8.wav",
            new Dictionary<string, byte[]>
            {
                ["INAM"] = EncodeNullTerminated("桜と風 (Live & Acoustic)", Encoding.UTF8),
                ["IART"] = EncodeNullTerminated("テスト演奏者", Encoding.UTF8),
                ["IPRD"] = EncodeNullTerminated("Album Beta 日本語アルバム", Encoding.UTF8)
            });

        // Act
        var actual = await sut.ExtractMetadataAsync(AudioPath.Create(wavPath));

        // Assert
        Assert.NotNull(actual);
        Assert.Equal("桜と風 (Live & Acoustic)", actual.Title);
        Assert.Equal("テスト演奏者", actual.Artist);
        Assert.Equal("Album Beta 日本語アルバム", actual.Album);
    }

    /// <summary>
    /// RIFF LIST/INFO チャンクの IPRD に日本語アルバム名（Shift-JIS / CP932）を持つ WAV ファイルから、フォールバックデコードにより文字化けせず抽出されることを検証します。
    /// </summary>
    [Fact]
    public async Task ExtractMetadataAsync_RIFFInfoの日本語ShiftJISIPRDを持つWAVファイル_文字化けなくアルバム名が抽出されること()
    {
        // Arrange
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Encoding shiftJis = Encoding.GetEncoding(932);
        var sut = new TagLibMetadataExtractor();
        string wavPath = CreateDummyWavFileWithRiffInfo(
            "album_beta_sjis.wav",
            new Dictionary<string, byte[]>
            {
                ["IPRD"] = EncodeNullTerminated("日本語アルバム", shiftJis)
            });

        // Act
        var actual = await sut.ExtractMetadataAsync(AudioPath.Create(wavPath));

        // Assert
        Assert.NotNull(actual);
        Assert.Equal("日本語アルバム", actual.Album);
    }

    /// <summary>
    /// RIFF LIST/INFO チャンクの IPRD が未設定（または空白のみ）で IALB が設定された WAV ファイルから、IALB がフォールバック抽出されることを検証します。
    /// </summary>
    [Fact]
    public async Task ExtractMetadataAsync_RIFFInfoのIPRDが空白でIALBを持つWAVファイル_IALBが抽出されること()
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        string wavPath = CreateDummyWavFileWithRiffInfo(
            "album_ialb.wav",
            new Dictionary<string, byte[]>
            {
                ["IPRD"] = EncodeNullTerminated("   ", Encoding.UTF8),
                ["IALB"] = EncodeNullTerminated("Fallback IALB Album", Encoding.UTF8)
            });

        // Act
        var actual = await sut.ExtractMetadataAsync(AudioPath.Create(wavPath));

        // Assert
        Assert.NotNull(actual);
        Assert.Equal("Fallback IALB Album", actual.Album);
    }

    /// <summary>
    /// タグ情報を持たない WAV ファイルの場合、従来通り Unknown Album にフォールバックされることを検証します。
    /// </summary>
    [Fact]
    public async Task ExtractMetadataAsync_タグなしWAVファイル_UnknownAlbumにフォールバックされること()
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        string wavPath = CreateDummyWavFile("no_tags_track.wav");

        // Act
        var actual = await sut.ExtractMetadataAsync(AudioPath.Create(wavPath));

        // Assert
        Assert.NotNull(actual);
        Assert.Equal("no_tags_track", actual.Title);
        Assert.Equal("Unknown Artist", actual.Artist);
        Assert.Equal("Unknown Album", actual.Album);
    }

    /// <summary>
    /// ID3v2 アルバムタグと RIFF LIST/INFO の IPRD が併存する WAV ファイルでは、ID3v2 側が優先されることを検証します。
    /// </summary>
    [Fact]
    public async Task ExtractMetadataAsync_ID3v2とRIFFInfoのアルバムタグ併存WAV_ID3v2が優先されること()
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        string wavPath = CreateDummyWavFileWithRiffInfo(
            "id3_and_riff_both.wav",
            new Dictionary<string, byte[]>
            {
                ["INAM"] = EncodeNullTerminated("RIFF Title", Encoding.UTF8),
                ["IPRD"] = EncodeNullTerminated("RIFF Album", Encoding.UTF8)
            });

        using (var tagFile = TagLib.File.Create(wavPath))
        {
            var id3v2Tag = tagFile.GetTag(TagLib.TagTypes.Id3v2, create: true);
            id3v2Tag.Album = "ID3v2 Priority Album";
            tagFile.Save();
        }

        // Act
        var actual = await sut.ExtractMetadataAsync(AudioPath.Create(wavPath));

        // Assert
        Assert.NotNull(actual);
        Assert.Equal("ID3v2 Priority Album", actual.Album);
    }

    /// <summary>
    /// ID3v2 タグ自体は存在するがアルバム名が空で、RIFF LIST/INFO の IPRD が存在する WAV ファイルでは、IPRD がフォールバック抽出されることを検証します。
    /// </summary>
    [Fact]
    public async Task ExtractMetadataAsync_ID3v2アルバム未設定かつRIFFInfoのIPRD併存WAV_IPRDがフォールバック抽出されること()
    {
        // Arrange
        var sut = new TagLibMetadataExtractor();
        string wavPath = CreateDummyWavFileWithRiffInfo(
            "id3_empty_album_and_riff.wav",
            new Dictionary<string, byte[]>
            {
                ["IPRD"] = EncodeNullTerminated("RIFF Fallback Album", Encoding.UTF8)
            });

        using (var tagFile = TagLib.File.Create(wavPath))
        {
            var id3v2Tag = tagFile.GetTag(TagLib.TagTypes.Id3v2, create: true);
            id3v2Tag.Title = "ID3v2 Title Only";
            tagFile.Save();
        }

        // Act
        var actual = await sut.ExtractMetadataAsync(AudioPath.Create(wavPath));

        // Assert
        Assert.NotNull(actual);
        Assert.Equal("ID3v2 Title Only", actual.Title);
        Assert.Equal("RIFF Fallback Album", actual.Album);
    }

    /// <summary>
    /// ExtractDisplayTags へ TagLib.Riff.InfoTag を直接渡した際も IPRD / IALB フォールバックと既存の Album 優先が機能することを検証します。
    /// </summary>
    [Fact]
    public void ExtractDisplayTags_RiffInfoTag直接指定_IPRDとIALBフォールバックおよびAlbum優先が機能すること()
    {
        // Arrange
        var infoTagWithIprd = new TagLib.Riff.InfoTag();
        infoTagWithIprd.SetValue("IPRD", "Direct IPRD Album");

        var infoTagWithIalb = new TagLib.Riff.InfoTag();
        infoTagWithIalb.SetValue("IALB", "Direct IALB Album");

        var infoTagWithBothAlbumAndIprd = new TagLib.Riff.InfoTag
        {
            Album = "Explicit Tag Album"
        };
        infoTagWithBothAlbumAndIprd.SetValue("IPRD", "Secondary IPRD Album");

        // Act
        var (_, _, albumFromIprd, _) = TagLibMetadataExtractor.ExtractDisplayTags(infoTagWithIprd, "a.wav");
        var (_, _, albumFromIalb, _) = TagLibMetadataExtractor.ExtractDisplayTags(infoTagWithIalb, "b.wav");
        var (_, _, albumFromExplicit, _) = TagLibMetadataExtractor.ExtractDisplayTags(infoTagWithBothAlbumAndIprd, "c.wav");

        // Assert
        Assert.Equal("Direct IPRD Album", albumFromIprd);
        Assert.Equal("Direct IALB Album", albumFromIalb);
        Assert.Equal("Explicit Tag Album", albumFromExplicit);
    }

    /// <summary>
    /// 0 バイトの破損ファイルに対して ExtractMetadataAsync を実行した際、null を返しつつファイル名（フルパス非露出）と理由を含む WARN ログを出力することを検証します（#1253）。
    /// </summary>
    [Fact]
    public async Task ExtractMetadataAsync_0バイト破損ファイル指定時_nullを返しファイル名付きのWARNログを出力すること()
    {
        // Arrange
        string zeroBytePath = Path.Combine(_tempDirectory, "corrupted_zero_byte.wav");
        await File.WriteAllBytesAsync(zeroBytePath, Array.Empty<byte>());

        var warnings = new List<string>();
        var loggerMock = new Mock<IAppLogger>();
        loggerMock.Setup(l => l.Warn(It.IsAny<string>(), It.IsAny<Exception?>()))
            .Callback<string, Exception?>((msg, _) => warnings.Add(msg));

        var sut = new TagLibMetadataExtractor(logger: loggerMock.Object);

        // Act
        var actual = await sut.ExtractMetadataAsync(AudioPath.Create(zeroBytePath));

        // Assert
        Assert.Null(actual);
        string logged = Assert.Single(warnings);
        Assert.Contains("corrupted_zero_byte.wav", logged, StringComparison.Ordinal);
        Assert.Contains("0 バイト", logged, StringComparison.Ordinal);
        Assert.DoesNotContain(_tempDirectory, logged, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 破損した非空ファイルのメタデータ解析に失敗してフォールバックした際、最小限トラックを返しつつファイル名付きの WARN ログを出力することを検証します（#1253）。
    /// </summary>
    [Fact]
    public async Task ExtractMetadataAsync_破損バイナリファイル解析失敗時_フォールバックトラックを返しWARNログを出力すること()
    {
        // Arrange
        string corruptPath = Path.Combine(_tempDirectory, "corrupted_payload.mp3");
        await File.WriteAllBytesAsync(corruptPath, [0x00, 0x01, 0x02, 0x03, 0x04]);

        var warnings = new List<string>();
        var loggerMock = new Mock<IAppLogger>();
        loggerMock.Setup(l => l.Warn(It.IsAny<string>(), It.IsAny<Exception?>()))
            .Callback<string, Exception?>((msg, _) => warnings.Add(msg));

        var sut = new TagLibMetadataExtractor(logger: loggerMock.Object);

        // Act
        var actual = await sut.ExtractMetadataAsync(AudioPath.Create(corruptPath));

        // Assert
        Assert.NotNull(actual);
        Assert.Equal("MP3", actual.Format);
        string logged = Assert.Single(warnings);
        Assert.Contains("corrupted_payload.mp3", logged, StringComparison.Ordinal);
        Assert.DoesNotContain(_tempDirectory, logged, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FakeAudioCodec : TagLib.IAudioCodec
    {
        public FakeAudioCodec(string description)
        {
            Description = description;
        }

        public string Description { get; }
        public TimeSpan Duration => TimeSpan.FromSeconds(10);
        public TagLib.MediaTypes MediaTypes => TagLib.MediaTypes.Audio;
        public int AudioBitrate => 1000;
        public int AudioSampleRate => 44100;
        public int AudioChannels => 2;
    }
}
