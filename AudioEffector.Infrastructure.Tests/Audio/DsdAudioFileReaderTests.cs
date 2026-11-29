using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Audio;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Infrastructure.LrcGeneration;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Audio;

/// <summary>
/// DSD ファイル（.dsf / .dff）のヘッダ解析、メタデータ／カバーアート抽出、リアルタイム PCM デシメーション、LRC デコードおよびパススルー転送を検証するテストクラス
/// </summary>
public sealed class DsdAudioFileReaderTests : IDisposable
{
    private readonly string _tempDirectory;

    public DsdAudioFileReaderTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "AudioEffectorTests_Dsd", Guid.NewGuid().ToString("N"));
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

    /// <summary>
    /// 合成 DSF ファイル（DSD64）からヘッダ・ID3v2 メタデータ・カバーアートが正しく抽出されることを検証します。
    /// </summary>
    [Fact]
    public async Task TagLibMetadataExtractor_DSFファイル_メタデータとカバーアートを正しく抽出できること()
    {
        // Arrange
        byte[] dummyJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0xFF, 0xD9];
        byte[] id3Bytes = BuildId3v2Tag("DSD Test Track", "DSD Artist", "DSD Album", "Jazz", 2026, 3, dummyJpeg);
        string dsfPath = CreateSyntheticDsfFile(
            "sample_dsd64.dsf",
            sampleRate: 2_822_400,
            channels: 2,
            blockSizePerChannel: 64,
            blocksCount: 8,
            isLsbFirst: true,
            audioPattern: 0xFF,
            id3v2Bytes: id3Bytes);
        var sut = new TagLibMetadataExtractor();

        // Act
        var track = await sut.ExtractMetadataAsync(AudioPath.Create(dsfPath));
        var artBytes = await sut.ExtractAlbumArtBytesAsync(AudioPath.Create(dsfPath));

        // Assert
        Assert.NotNull(track);
        Assert.Equal("DSD Test Track", track.Title);
        Assert.Equal("DSD Artist", track.Artist);
        Assert.Equal("DSD Album", track.Album);
        Assert.Equal("Jazz", track.Genre);
        Assert.Equal(2026u, track.Year);
        Assert.Equal(3u, track.TrackNumber);
        Assert.Equal("DSF", track.Format);
        Assert.Equal(2_822_400, track.SampleRate);
        Assert.Equal(1, track.BitsPerSample);
        Assert.True(track.IsLossless);
        Assert.True(track.IsHiRes);
        Assert.Equal("Hi-Res", track.QualityLabel);
        Assert.Equal("1bit/2.8MHz DSF (DSD64)", track.QualityInfo);
        Assert.True(track.Duration > TimeSpan.Zero);
        Assert.NotNull(artBytes);
        Assert.Equal(dummyJpeg, artBytes);
    }

    /// <summary>
    /// 合成 DSDIFF (.dff) ファイル（DSD128）からヘッダ・ID3v2 メタデータ・カバーアートが正しく抽出されることを検証します。
    /// </summary>
    [Fact]
    public async Task TagLibMetadataExtractor_DFFファイル_メタデータとカバーアートを正しく抽出できること()
    {
        // Arrange
        byte[] dummyPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        byte[] id3Bytes = BuildId3v2Tag("DFF Track", "DFF Artist", "DFF Album", "Classical", 2025, 1, dummyPng);
        string dffPath = CreateSyntheticDffFile(
            "sample_dsd128.dff",
            sampleRate: 5_644_800,
            channels: 2,
            bytesPerChannel: 512,
            isDstCompressed: false,
            audioPattern: 0xFF,
            id3v2Bytes: id3Bytes);
        var sut = new TagLibMetadataExtractor();

        // Act
        var track = await sut.ExtractMetadataAsync(AudioPath.Create(dffPath));
        var artBytes = await sut.ExtractAlbumArtBytesAsync(AudioPath.Create(dffPath));

        // Assert
        Assert.NotNull(track);
        Assert.Equal("DFF Track", track.Title);
        Assert.Equal("DFF Artist", track.Artist);
        Assert.Equal("DFF Album", track.Album);
        Assert.Equal("DFF", track.Format);
        Assert.Equal(5_644_800, track.SampleRate);
        Assert.Equal(1, track.BitsPerSample);
        Assert.True(track.IsLossless);
        Assert.True(track.IsHiRes);
        Assert.Equal("1bit/5.6MHz DFF (DSD128)", track.QualityInfo);
        Assert.NotNull(artBytes);
        Assert.Equal(dummyPng, artBytes);
    }

    /// <summary>
    /// DSF ファイルを DsdAudioFileReader でデコードした際、有限値かつ有音の PCM 出力・シーク後の再読み出し・EOF 返却が正常に動作することを検証します。
    /// </summary>
    [Theory]
    [InlineData(2_822_400, 88_200, true)]
    [InlineData(5_644_800, 176_400, true)]
    [InlineData(11_289_600, 176_400, false)]
    public void DsdAudioFileReader_DSFファイル_PCM変換とシークおよびEOF返却が正常に動作すること(
        int dsdSampleRate,
        int expectedPcmRate,
        bool isLsbFirst)
    {
        // Arrange
        string dsfPath = CreateSyntheticDsfFile(
            $"decode_{dsdSampleRate}_{isLsbFirst}.dsf",
            sampleRate: dsdSampleRate,
            channels: 2,
            blockSizePerChannel: 128,
            blocksCount: 4,
            isLsbFirst: isLsbFirst,
            audioPattern: 0xFF,
            id3v2Bytes: null);

        using var sut = AudioStreamReaderFactory.Create(dsfPath);

        // Act & Assert: 出力フォーマット検証
        Assert.IsType<DsdAudioFileReader>(sut);
        Assert.Equal(expectedPcmRate, sut.WaveFormat.SampleRate);
        Assert.Equal(2, sut.WaveFormat.Channels);
        Assert.True(sut.Length > 0);

        float[] buffer = new float[256];
        int totalRead = 0;
        bool hasNonZeroSignal = false;
        int read;
        while ((read = sut.Read(buffer, 0, buffer.Length)) > 0)
        {
            totalRead += read;
            for (int i = 0; i < read; i++)
            {
                Assert.True(float.IsFinite(buffer[i]));
                Assert.InRange(buffer[i], -1.0f, 1.0f);
                if (Math.Abs(buffer[i]) > 0.01f)
                {
                    hasNonZeroSignal = true;
                }
            }
        }

        Assert.True(totalRead > 0);
        Assert.True(hasNonZeroSignal);

        // EOF 後は 0 を返却
        Assert.Equal(0, sut.Read(buffer, 0, buffer.Length));

        // シーク後に再び読み出せること
        sut.Position = sut.Length / 2;
        int afterSeekRead = sut.Read(buffer, 0, buffer.Length);
        Assert.True(afterSeekRead > 0);
        for (int i = 0; i < afterSeekRead; i++)
        {
            Assert.True(float.IsFinite(buffer[i]));
            Assert.InRange(buffer[i], -1.0f, 1.0f);
        }
    }

    /// <summary>
    /// DSDIFF (.dff) ファイルを DsdAudioFileReader でデコードした際、有音 PCM 出力および EOF 到達が正常に動作することを検証します。
    /// </summary>
    [Fact]
    public void DsdAudioFileReader_DFFファイル_PCM変換とEOF返却が正常に動作すること()
    {
        // Arrange
        string dffPath = CreateSyntheticDffFile(
            "decode_dff.dff",
            sampleRate: 2_822_400,
            channels: 2,
            bytesPerChannel: 256,
            isDstCompressed: false,
            audioPattern: 0x00,
            id3v2Bytes: null);

        using var sut = new DsdAudioFileReader(dffPath);

        // Act
        float[] buffer = new float[128];
        int totalSamples = 0;
        bool hasNonZeroSignal = false;
        int read;
        while ((read = sut.Read(buffer, 0, buffer.Length)) > 0)
        {
            totalSamples += read;
            for (int i = 0; i < read; i++)
            {
                Assert.True(float.IsFinite(buffer[i]));
                Assert.InRange(buffer[i], -1.0f, 1.0f);
                if (Math.Abs(buffer[i]) > 0.01f)
                {
                    hasNonZeroSignal = true;
                }
            }
        }

        // Assert
        Assert.True(totalSamples > 0);
        Assert.True(hasNonZeroSignal);
        Assert.Equal(0, sut.Read(buffer, 0, buffer.Length));
    }

    /// <summary>
    /// DST 圧縮の DSDIFF ファイルは再生リーダーで NotSupportedException を送出し、メタデータ抽出ではクラッシュせず安全にフォールバックすることを検証します。
    /// </summary>
    [Fact]
    public async Task Dsd_DST圧縮ファイル_再生はNotSupportedExceptionかつメタデータ抽出は安全にフォールバックすること()
    {
        // Arrange
        string dstDffPath = CreateSyntheticDffFile(
            "compressed_dst.dff",
            sampleRate: 2_822_400,
            channels: 2,
            bytesPerChannel: 64,
            isDstCompressed: true,
            audioPattern: 0x69,
            id3v2Bytes: null);
        var extractor = new TagLibMetadataExtractor();

        // Act
        var header = DsdFormatParser.ParseHeader(dstDffPath);
        var track = await extractor.ExtractMetadataAsync(AudioPath.Create(dstDffPath));

        // Assert
        Assert.True(header.IsDstCompressed);
        Assert.NotNull(track);
        Assert.Equal("DFF", track.Format);
        Assert.Throws<NotSupportedException>(() => new DsdAudioFileReader(dstDffPath));
    }

    /// <summary>
    /// LRC 自動生成用の AudioPcmDecoder が DSF ファイルを 16kHz モノラル PCM へデコードできることを検証します。
    /// </summary>
    [Fact]
    public async Task AudioPcmDecoder_DSFファイル_16kHzモノラルPCMへデコードできること()
    {
        // Arrange
        string dsfPath = CreateSyntheticDsfFile(
            "lrc_input.dsf",
            sampleRate: 2_822_400,
            channels: 2,
            blockSizePerChannel: 512,
            blocksCount: 4,
            isLsbFirst: true,
            audioPattern: 0xFF,
            id3v2Bytes: null);
        var sut = new AudioPcmDecoder();

        // Act
        var decoded = await sut.DecodeToMono16kHzAsync(dsfPath);

        // Assert
        Assert.NotNull(decoded);
        Assert.True(decoded.Samples.Length > 0);
        Assert.All(decoded.Samples, s => Assert.True(float.IsFinite(s)));
    }

    /// <summary>
    /// 機器転送サービスが .dsf / .dff ファイルをパススルー対象（NeedsTranscode = false）として扱うことを検証します。
    /// </summary>
    [Theory]
    [InlineData(@"C:\Music\track.dsf")]
    [InlineData(@"C:\Music\track.dff")]
    public void MediaFoundationAudioTranscodeService_DSDファイル_パススルー転送と判定されること(string filePath)
    {
        // Arrange
        var sut = new MediaFoundationAudioTranscodeService();
        var options = new AudioTranscodeOptions
        {
            ConvertFlacToMp3 = true,
            ConvertMp4ToM4a = true
        };

        // Act
        bool needsTranscode = sut.NeedsTranscode(filePath, options);

        // Assert
        Assert.False(needsTranscode);
    }

    /// <summary>
    /// DSF の BlockSizePerChannel が 1 PCM サンプルあたりの必要 DSD バイト数より小さい場合でも正常にデコードできることを検証します。
    /// </summary>
    [Fact]
    public void DsdAudioFileReader_極小ブロックサイズのDSFファイル_正常にPCMフレームを生成できること()
    {
        // Arrange: DSD64 では _bytesPerPcmSample == 4 だが、blockSizePerChannel == 2 を指定
        string dsfPath = CreateSyntheticDsfFile(
            "tiny_block.dsf",
            sampleRate: 2_822_400,
            channels: 2,
            blockSizePerChannel: 2,
            blocksCount: 16,
            isLsbFirst: true,
            audioPattern: 0xFF,
            id3v2Bytes: null);

        using var sut = new DsdAudioFileReader(dsfPath);

        // Act
        float[] buffer = new float[64];
        int read = sut.Read(buffer, 0, buffer.Length);

        // Assert
        Assert.True(read > 0);
        for (int i = 0; i < read; i++)
        {
            Assert.True(float.IsFinite(buffer[i]));
        }
    }

    /// <summary>
    /// Dispose 後の Read および Position 設定が ObjectDisposedException を送出することを検証します。
    /// </summary>
    [Fact]
    public void DsdAudioFileReader_Dispose後の操作_ObjectDisposedExceptionを送出すること()
    {
        // Arrange
        string dsfPath = CreateSyntheticDsfFile(
            "dispose_check.dsf",
            sampleRate: 2_822_400,
            channels: 2,
            blockSizePerChannel: 64,
            blocksCount: 2,
            isLsbFirst: true,
            audioPattern: 0x69,
            id3v2Bytes: null);
        var sut = new DsdAudioFileReader(dsfPath);
        sut.Dispose();

        // Act & Assert
        Assert.Throws<ObjectDisposedException>(() => sut.Read(new float[16], 0, 16));
        Assert.Throws<ObjectDisposedException>(() => sut.Position = 0);
    }

    /// <summary>
    /// DSDIFF ファイル内にサイズ 0 の空チャンクが存在しても後続の DSD および ID3 チャンクを正常に解析できることを検証します。
    /// </summary>
    [Fact]
    public async Task DsdFormatParser_DSDIFF空チャンク混在_後続DSDとID3チャンクを正しく解析できること()
    {
        // Arrange
        string path = Path.Combine(_tempDirectory, "empty_chunk.dff");
        byte[] id3Bytes = BuildId3v2Tag("After Empty Chunk", "Artist", "Album", "Rock", 2026, 1, null);

        using var propPayload = new MemoryStream();
        propPayload.Write("SND "u8);
        WriteBeChunk(propPayload, "FS  ", buf =>
        {
            Span<byte> fs = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(fs, 2_822_400);
            buf.Write(fs);
        });
        WriteBeChunk(propPayload, "CHNL", buf =>
        {
            Span<byte> ch = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(ch, 2);
            buf.Write(ch);
            buf.Write("SLFT"u8);
            buf.Write("SRGT"u8);
        });
        WriteBeChunk(propPayload, "CMPR", buf =>
        {
            buf.Write("DSD "u8);
            buf.WriteByte(0);
        });

        using var body = new MemoryStream();
        body.Write("DSD "u8);
        WriteBeChunk(body, "PROP", s => s.Write(propPayload.ToArray()));
        WriteBeChunk(body, "COMT", _ => { }); // サイズ 0 の空チャンク
        WriteBeChunk(body, "DSD ", s =>
        {
            byte[] audio = new byte[128];
            Array.Fill(audio, (byte)0xFF);
            s.Write(audio);
        });
        WriteBeChunk(body, "ID3 ", s => s.Write(id3Bytes));

        byte[] bodyBytes = body.ToArray();
        using var fileStream = new MemoryStream();
        fileStream.Write("FRM8"u8);
        byte[] sizeBuf = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(sizeBuf, (ulong)bodyBytes.Length);
        fileStream.Write(sizeBuf);
        fileStream.Write(bodyBytes);
        File.WriteAllBytes(path, fileStream.ToArray());

        // Act
        var header = DsdFormatParser.ParseHeader(path);
        var extractor = new TagLibMetadataExtractor();
        var track = await extractor.ExtractMetadataAsync(AudioPath.Create(path));

        // Assert
        Assert.Equal(128, header.AudioDataSize);
        Assert.True(header.Id3Offset > 0);
        Assert.NotNull(track);
        Assert.Equal("After Empty Chunk", track.Title);
    }

    /// <summary>
    /// 異常なチャンクサイズや過大な BlockSizePerChannel を持つ破損 DSF ヘッダに対して InvalidDataException を送出することを検証します。
    /// </summary>
    [Theory]
    [InlineData(20UL, 4096U)]          // fmtChunkSize < 52
    [InlineData(52UL, 2_000_000U)]     // blockSizePerChannel > MaxBlockSizePerChannel
    [InlineData(ulong.MaxValue, 4096U)] // ulong オーバーフロー相当
    public void DsdFormatParser_異常DSFヘッダ_InvalidDataExceptionを送出すること(ulong fmtChunkSize, uint blockSizePerChannel)
    {
        // Arrange
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
        bw.Write("DSD "u8.ToArray());
        bw.Write(28UL);
        bw.Write(200UL);
        bw.Write(0UL);

        bw.Write("fmt "u8.ToArray());
        bw.Write(fmtChunkSize);
        bw.Write(1U);
        bw.Write(0U);
        bw.Write(2U);
        bw.Write(2U);
        bw.Write(2_822_400U);
        bw.Write(1U);
        bw.Write(64UL);
        bw.Write(blockSizePerChannel);
        bw.Write(0U);

        bw.Write("data"u8.ToArray());
        bw.Write(12UL);
        bw.Flush();
        ms.Position = 0;

        // Act & Assert
        Assert.Throws<InvalidDataException>(() => DsdFormatParser.ParseHeader(ms));
    }

    private string CreateSyntheticDsfFile(
        string fileName,
        int sampleRate,
        int channels,
        int blockSizePerChannel,
        int blocksCount,
        bool isLsbFirst,
        byte audioPattern,
        byte[]? id3v2Bytes)
    {
        string path = Path.Combine(_tempDirectory, fileName);
        long audioDataBytes = (long)blockSizePerChannel * channels * blocksCount;
        ulong sampleCountPerChannel = (ulong)blockSizePerChannel * (ulong)blocksCount * 8UL;
        ulong dataChunkSize = 12UL + (ulong)audioDataBytes;
        ulong metadataOffset = id3v2Bytes != null && id3v2Bytes.Length > 0
            ? 28UL + 52UL + dataChunkSize
            : 0UL;
        ulong totalFileSize = 28UL + 52UL + dataChunkSize + (ulong)(id3v2Bytes?.Length ?? 0);

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);

        // DSD chunk (28 bytes)
        bw.Write("DSD "u8.ToArray());
        bw.Write(28UL);
        bw.Write(totalFileSize);
        bw.Write(metadataOffset);

        // fmt chunk (52 bytes)
        bw.Write("fmt "u8.ToArray());
        bw.Write(52UL);
        bw.Write(1U); // format version
        bw.Write(0U); // format ID (0 = DSD raw)
        bw.Write(channels == 1 ? 1U : 2U); // channel type
        bw.Write((uint)channels);
        bw.Write((uint)sampleRate);
        bw.Write(isLsbFirst ? 1U : 8U);
        bw.Write(sampleCountPerChannel);
        bw.Write((uint)blockSizePerChannel);
        bw.Write(0U); // reserved

        // data chunk
        bw.Write("data"u8.ToArray());
        bw.Write(dataChunkSize);
        byte[] blockData = new byte[blockSizePerChannel * channels];
        Array.Fill(blockData, audioPattern);
        for (int b = 0; b < blocksCount; b++)
        {
            bw.Write(blockData);
        }

        if (id3v2Bytes != null && id3v2Bytes.Length > 0)
        {
            bw.Write(id3v2Bytes);
        }

        bw.Flush();
        File.WriteAllBytes(path, ms.ToArray());
        return path;
    }

    private string CreateSyntheticDffFile(
        string fileName,
        int sampleRate,
        int channels,
        int bytesPerChannel,
        bool isDstCompressed,
        byte audioPattern,
        byte[]? id3v2Bytes)
    {
        string path = Path.Combine(_tempDirectory, fileName);

        // PROP sub-chunks
        using var propPayload = new MemoryStream();
        propPayload.Write("SND "u8);

        // FS chunk
        WriteBeChunk(propPayload, "FS  ", buf =>
        {
            Span<byte> fs = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(fs, (uint)sampleRate);
            buf.Write(fs);
        });

        // CHNL chunk
        WriteBeChunk(propPayload, "CHNL", buf =>
        {
            Span<byte> ch = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(ch, (ushort)channels);
            buf.Write(ch);
            for (int i = 0; i < channels; i++)
            {
                buf.Write(i == 0 ? "SLFT"u8 : "SRGT"u8);
            }
        });

        // CMPR chunk
        WriteBeChunk(propPayload, "CMPR", buf =>
        {
            buf.Write(isDstCompressed ? "DST "u8 : "DSD "u8);
            buf.WriteByte(0); // compression name length
        });

        byte[] propBytes = propPayload.ToArray();
        byte[] audioBytes = new byte[bytesPerChannel * channels];
        Array.Fill(audioBytes, audioPattern);

        using var body = new MemoryStream();
        body.Write("DSD "u8);
        WriteBeChunk(body, "PROP", s => s.Write(propBytes));
        WriteBeChunk(body, isDstCompressed ? "DST " : "DSD ", s => s.Write(audioBytes));
        if (id3v2Bytes != null && id3v2Bytes.Length > 0)
        {
            WriteBeChunk(body, "ID3 ", s => s.Write(id3v2Bytes));
        }

        byte[] bodyBytes = body.ToArray();
        using var fileStream = new MemoryStream();
        fileStream.Write("FRM8"u8);
        Span<byte> sizeBuf = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(sizeBuf, (ulong)bodyBytes.Length);
        fileStream.Write(sizeBuf);
        fileStream.Write(bodyBytes);

        File.WriteAllBytes(path, fileStream.ToArray());
        return path;
    }

    private static void WriteBeChunk(Stream stream, string chunkId, Action<MemoryStream> writePayload)
    {
        using var payload = new MemoryStream();
        writePayload(payload);
        byte[] bytes = payload.ToArray();

        stream.Write(Encoding.ASCII.GetBytes(chunkId));
        Span<byte> sizeBuf = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(sizeBuf, (ulong)bytes.Length);
        stream.Write(sizeBuf);
        stream.Write(bytes);
        if (bytes.Length % 2 == 1)
        {
            stream.WriteByte(0);
        }
    }

    private static byte[] BuildId3v2Tag(
        string title,
        string artist,
        string album,
        string genre,
        uint year,
        uint trackNumber,
        byte[]? pictureBytes)
    {
        var tag = new TagLib.Id3v2.Tag
        {
            Title = title,
            Performers = [artist],
            Album = album,
            Genres = [genre],
            Year = year,
            Track = trackNumber
        };

        if (pictureBytes != null && pictureBytes.Length > 0)
        {
            tag.Pictures =
            [
                new TagLib.Picture(new TagLib.ByteVector(pictureBytes))
                {
                    Type = TagLib.PictureType.FrontCover,
                    MimeType = "image/jpeg"
                }
            ];
        }

        return tag.Render().Data;
    }
}
