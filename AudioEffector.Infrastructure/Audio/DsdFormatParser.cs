using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// DSF (.dsf) および DSDIFF (.dff) のヘッダ・チャンク構造・埋め込み ID3v2 タグを解析する軽量パーサ
/// </summary>
public static class DsdFormatParser
{
    private const int DsfHeaderChunkSize = 28;
    private const int DsfFmtMinSize = 52;
    private const uint MaxBlockSizePerChannel = 1024 * 1024;
    private const int MaxId3TagBytes = 32 * 1024 * 1024;

    /// <summary>
    /// 指定されたファイルパスが DSD 拡張子（.dsf / .dff）かどうかを判定します
    /// </summary>
    /// <param name="filePath">判定対象のファイルパス</param>
    /// <returns>DSD 拡張子の場合は true</returns>
    public static bool IsDsdExtension(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        string ext = Path.GetExtension(filePath);
        return string.Equals(ext, ".dsf", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".dff", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// ファイルパスから DSD ヘッダ情報を解析します
    /// </summary>
    /// <param name="filePath">DSD ファイルパス</param>
    /// <returns>解析された <see cref="DsdFileHeader"/></returns>
    public static DsdFileHeader ParseHeader(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("ファイルパスが指定されていません。", nameof(filePath));
        }

        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ParseHeader(stream);
    }

    /// <summary>
    /// シーク可能なストリームから DSD ヘッダ情報を解析します
    /// </summary>
    /// <param name="stream">読み込み元のシーク可能なストリーム</param>
    /// <returns>解析された <see cref="DsdFileHeader"/></returns>
    public static DsdFileHeader ParseHeader(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanSeek || !stream.CanRead)
        {
            throw new ArgumentException("シークおよび読み取り可能なストリームを指定してください。", nameof(stream));
        }

        stream.Position = 0;
        Span<byte> magic = stackalloc byte[4];
        if (ReadExact(stream, magic) < 4)
        {
            throw new InvalidDataException("DSD ファイルのヘッダが不足しています。");
        }

        stream.Position = 0;
        if (magic[0] == (byte)'D' && magic[1] == (byte)'S' && magic[2] == (byte)'D' && magic[3] == (byte)' ')
        {
            return ParseDsfHeader(stream);
        }

        if (magic[0] == (byte)'F' && magic[1] == (byte)'R' && magic[2] == (byte)'M' && magic[3] == (byte)'8')
        {
            return ParseDsdiffHeader(stream);
        }

        throw new InvalidDataException("有効な DSF または DSDIFF ヘッダではありません。");
    }

    /// <summary>
    /// 解析済みヘッダ情報に基づき、ストリーム内の埋め込み ID3v2 タグを読み取ります
    /// </summary>
    /// <param name="stream">DSD ファイルストリーム</param>
    /// <param name="header">解析済みヘッダ情報</param>
    /// <returns>抽出された <see cref="TagLib.Tag"/>（存在しない・解析不能時は null）</returns>
    public static TagLib.Tag? TryReadId3v2Tag(Stream stream, DsdFileHeader header)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(header);

        if (header.Id3Offset <= 0 || header.Id3Size <= 10 || header.Id3Size > MaxId3TagBytes)
        {
            return null;
        }

        if (header.Id3Offset + header.Id3Size > stream.Length)
        {
            long available = stream.Length - header.Id3Offset;
            if (available <= 10 || available > MaxId3TagBytes)
            {
                return null;
            }
        }

        long bytesToRead = Math.Min(header.Id3Size, stream.Length - header.Id3Offset);
        if (bytesToRead <= 10 || bytesToRead > MaxId3TagBytes)
        {
            return null;
        }

        try
        {
            stream.Position = header.Id3Offset;
            byte[] buffer = new byte[bytesToRead];
            int totalRead = ReadExact(stream, buffer);
            if (totalRead < 10)
            {
                return null;
            }

            // "ID3" シグネチャ確認
            if (buffer[0] != (byte)'I' || buffer[1] != (byte)'D' || buffer[2] != (byte)'3')
            {
                return null;
            }

            var abstraction = new MemoryId3FileAbstraction("embedded.mp3", buffer, totalRead);
            using var tagFile = TagLib.File.Create(abstraction, "taglib/mp3", TagLib.ReadStyle.None);
            return tagFile.GetTag(TagLib.TagTypes.Id3v2, false) ?? tagFile.Tag;
        }
        catch
        {
            return null;
        }
    }

    private static DsdFileHeader ParseDsfHeader(Stream stream)
    {
        long fileLength = stream.Length;
        ulong fileLengthU = (ulong)Math.Max(0L, fileLength);
        Span<byte> dsdChunk = stackalloc byte[DsfHeaderChunkSize];
        if (ReadExact(stream, dsdChunk) < DsfHeaderChunkSize)
        {
            throw new InvalidDataException("DSF の DSD チャンクが不完全です。");
        }

        ulong dsdChunkSize = BinaryPrimitives.ReadUInt64LittleEndian(dsdChunk.Slice(4, 8));
        ulong metadataPointer = BinaryPrimitives.ReadUInt64LittleEndian(dsdChunk.Slice(20, 8));
        if (dsdChunkSize < DsfHeaderChunkSize || dsdChunkSize > fileLengthU)
        {
            throw new InvalidDataException($"DSF の DSD チャンクサイズが不正です: {dsdChunkSize}");
        }

        stream.Position = (long)dsdChunkSize;
        Span<byte> fmtChunk = stackalloc byte[DsfFmtMinSize];
        if (ReadExact(stream, fmtChunk) < DsfFmtMinSize)
        {
            throw new InvalidDataException("DSF の fmt チャンクが不完全です。");
        }

        if (fmtChunk[0] != (byte)'f' || fmtChunk[1] != (byte)'m' || fmtChunk[2] != (byte)'t' || fmtChunk[3] != (byte)' ')
        {
            throw new InvalidDataException("DSF の fmt チャンクが見つかりません。");
        }

        ulong fmtChunkSize = BinaryPrimitives.ReadUInt64LittleEndian(fmtChunk.Slice(4, 8));
        if (fmtChunkSize < DsfFmtMinSize || fmtChunkSize > fileLengthU - dsdChunkSize)
        {
            throw new InvalidDataException($"DSF の fmt チャンクサイズが不正です: {fmtChunkSize}");
        }

        uint formatId = BinaryPrimitives.ReadUInt32LittleEndian(fmtChunk.Slice(16, 4));
        uint channelsU = BinaryPrimitives.ReadUInt32LittleEndian(fmtChunk.Slice(24, 4));
        uint sampleRateU = BinaryPrimitives.ReadUInt32LittleEndian(fmtChunk.Slice(28, 4));
        uint bitsPerSampleField = BinaryPrimitives.ReadUInt32LittleEndian(fmtChunk.Slice(32, 4));
        ulong sampleCount = BinaryPrimitives.ReadUInt64LittleEndian(fmtChunk.Slice(36, 8));
        uint blockSizePerChannelU = BinaryPrimitives.ReadUInt32LittleEndian(fmtChunk.Slice(44, 4));

        if (channelsU == 0 || channelsU > 8)
        {
            throw new InvalidDataException($"DSF のチャンネル数が不正です: {channelsU}");
        }

        if (sampleRateU == 0 || sampleRateU > int.MaxValue)
        {
            throw new InvalidDataException($"DSF のサンプリング周波数が不正です: {sampleRateU}");
        }

        if (blockSizePerChannelU > MaxBlockSizePerChannel)
        {
            throw new InvalidDataException($"DSF のブロックサイズが許容上限を超えています: {blockSizePerChannelU}");
        }

        int channels = (int)channelsU;
        int sampleRate = (int)sampleRateU;
        int blockSizePerChannel = blockSizePerChannelU == 0 ? 4096 : (int)blockSizePerChannelU;

        ulong dataChunkPosU = dsdChunkSize + fmtChunkSize;
        if (fileLengthU - dataChunkPosU < 12UL)
        {
            throw new InvalidDataException("DSF の data チャンクが見つかりません。");
        }

        stream.Position = (long)dataChunkPosU;
        Span<byte> dataHeader = stackalloc byte[12];
        if (ReadExact(stream, dataHeader) < 12)
        {
            throw new InvalidDataException("DSF の data チャンクヘッダが不完全です。");
        }

        if (dataHeader[0] != (byte)'d' || dataHeader[1] != (byte)'a' || dataHeader[2] != (byte)'t' || dataHeader[3] != (byte)'a')
        {
            throw new InvalidDataException("DSF の data チャンクシグネチャが不正です。");
        }

        ulong dataChunkSize = BinaryPrimitives.ReadUInt64LittleEndian(dataHeader.Slice(4, 8));
        if (dataChunkSize < 12UL)
        {
            throw new InvalidDataException($"DSF の data チャンクサイズが不正です: {dataChunkSize}");
        }

        ulong audioDataOffsetU = dataChunkPosU + 12UL;
        ulong maxAvailableAudioBytesU = fileLengthU - audioDataOffsetU;
        if (metadataPointer > audioDataOffsetU && metadataPointer <= fileLengthU)
        {
            maxAvailableAudioBytesU = Math.Min(maxAvailableAudioBytesU, metadataPointer - audioDataOffsetU);
        }

        ulong declaredAudioBytesU = dataChunkSize - 12UL;
        long audioDataOffset = (long)audioDataOffsetU;
        long audioDataSize = (long)Math.Min(declaredAudioBytesU, maxAvailableAudioBytesU);

        long id3Offset = 0;
        long id3Size = 0;
        if (metadataPointer > 0UL && metadataPointer < fileLengthU)
        {
            id3Offset = (long)metadataPointer;
            id3Size = fileLength - id3Offset;
        }

        // DSF 仕様: bitsPerSampleField == 1 は LSB-first、8 は MSB-first
        bool isLsbFirst = bitsPerSampleField != 8;
        bool isDstCompressed = formatId != 0;

        long safeSampleCount = sampleCount > long.MaxValue ? long.MaxValue : (long)sampleCount;
        if (safeSampleCount <= 0 && audioDataSize > 0 && !isDstCompressed)
        {
            safeSampleCount = (audioDataSize / channels) * 8L;
        }

        return new DsdFileHeader(
            ContainerType: DsdContainerType.Dsf,
            Channels: channels,
            SampleRate: sampleRate,
            SampleCountPerChannel: safeSampleCount,
            IsLsbFirst: isLsbFirst,
            BlockSizePerChannel: blockSizePerChannel,
            AudioDataOffset: audioDataOffset,
            AudioDataSize: audioDataSize,
            IsDstCompressed: isDstCompressed,
            Id3Offset: id3Offset,
            Id3Size: id3Size);
    }

    private static DsdFileHeader ParseDsdiffHeader(Stream stream)
    {
        long fileLength = stream.Length;
        Span<byte> frm8Header = stackalloc byte[16];
        if (ReadExact(stream, frm8Header) < 16)
        {
            throw new InvalidDataException("DSDIFF の FRM8 ヘッダが不完全です。");
        }

        ulong containerPayloadSize = BinaryPrimitives.ReadUInt64BigEndian(frm8Header.Slice(4, 8));
        if (frm8Header[12] != (byte)'D' || frm8Header[13] != (byte)'S' || frm8Header[14] != (byte)'D' || frm8Header[15] != (byte)' ')
        {
            throw new InvalidDataException("DSDIFF の形式識別子が DSD ではありません。");
        }

        long containerEnd = Math.Min(fileLength, 12L + (long)Math.Min(containerPayloadSize, (ulong)(fileLength - 12)));

        int channels = 2;
        int sampleRate = 0;
        bool isDstCompressed = false;
        long audioDataOffset = 0;
        long audioDataSize = 0;
        long id3Offset = 0;
        long id3Size = 0;

        Span<byte> chunkHeader = stackalloc byte[12];
        while (stream.Position + 12 <= containerEnd)
        {
            if (ReadExact(stream, chunkHeader) < 12)
            {
                break;
            }

            string chunkId = Encoding.ASCII.GetString(chunkHeader.Slice(0, 4));
            ulong chunkSizeU = BinaryPrimitives.ReadUInt64BigEndian(chunkHeader.Slice(4, 8));
            long payloadStart = stream.Position;
            long chunkSize = (long)Math.Min(chunkSizeU, (ulong)Math.Max(0, containerEnd - payloadStart));
            long nextChunkPos = payloadStart + chunkSize + (chunkSize % 2 == 1 ? 1 : 0);

            if (chunkId == "PROP")
            {
                ParseDsdiffPropChunk(stream, payloadStart, chunkSize, ref sampleRate, ref channels, ref isDstCompressed);
            }
            else if (chunkId == "DSD ")
            {
                audioDataOffset = payloadStart;
                audioDataSize = chunkSize;
            }
            else if (chunkId == "DST ")
            {
                isDstCompressed = true;
                audioDataOffset = payloadStart;
                audioDataSize = chunkSize;
            }
            else if (chunkId == "ID3 ")
            {
                id3Offset = payloadStart;
                id3Size = chunkSize;
            }

            if (nextChunkPos < payloadStart || nextChunkPos > fileLength)
            {
                break;
            }

            stream.Position = nextChunkPos;
        }

        if (sampleRate <= 0)
        {
            throw new InvalidDataException("DSDIFF のサンプリング周波数（FS チャンク）が見つかりません。");
        }

        if (channels <= 0 || channels > 8)
        {
            throw new InvalidDataException($"DSDIFF のチャンネル数が不正です: {channels}");
        }

        long sampleCountPerChannel = !isDstCompressed && audioDataSize > 0
            ? (audioDataSize / channels) * 8L
            : 0L;

        return new DsdFileHeader(
            ContainerType: DsdContainerType.Dsdiff,
            Channels: channels,
            SampleRate: sampleRate,
            SampleCountPerChannel: sampleCountPerChannel,
            IsLsbFirst: false, // DSDIFF は常に MSB-first
            BlockSizePerChannel: 1, // バイトインターリーブ
            AudioDataOffset: audioDataOffset,
            AudioDataSize: audioDataSize,
            IsDstCompressed: isDstCompressed,
            Id3Offset: id3Offset,
            Id3Size: id3Size);
    }

    private static void ParseDsdiffPropChunk(
        Stream stream,
        long payloadStart,
        long chunkSize,
        ref int sampleRate,
        ref int channels,
        ref bool isDstCompressed)
    {
        if (chunkSize < 4)
        {
            return;
        }

        stream.Position = payloadStart;
        Span<byte> propType = stackalloc byte[4];
        if (ReadExact(stream, propType) < 4)
        {
            return;
        }

        if (propType[0] != (byte)'S' || propType[1] != (byte)'N' || propType[2] != (byte)'D' || propType[3] != (byte)' ')
        {
            return;
        }

        long propEnd = payloadStart + chunkSize;
        Span<byte> subHeader = stackalloc byte[12];
        Span<byte> fsBuf = stackalloc byte[4];
        Span<byte> chBuf = stackalloc byte[2];
        Span<byte> cmprBuf = stackalloc byte[4];
        while (stream.Position + 12 <= propEnd)
        {
            if (ReadExact(stream, subHeader) < 12)
            {
                break;
            }

            string subId = Encoding.ASCII.GetString(subHeader.Slice(0, 4));
            ulong subSizeU = BinaryPrimitives.ReadUInt64BigEndian(subHeader.Slice(4, 8));
            long subPayloadStart = stream.Position;
            long subSize = (long)Math.Min(subSizeU, (ulong)Math.Max(0, propEnd - subPayloadStart));
            long nextSubPos = subPayloadStart + subSize + (subSize % 2 == 1 ? 1 : 0);

            if (subId == "FS  " && subSize >= 4)
            {
                if (ReadExact(stream, fsBuf) == 4)
                {
                    sampleRate = (int)BinaryPrimitives.ReadUInt32BigEndian(fsBuf);
                }
            }
            else if (subId == "CHNL" && subSize >= 2)
            {
                if (ReadExact(stream, chBuf) == 2)
                {
                    channels = BinaryPrimitives.ReadUInt16BigEndian(chBuf);
                }
            }
            else if (subId == "CMPR" && subSize >= 4)
            {
                if (ReadExact(stream, cmprBuf) == 4)
                {
                    string cmpr = Encoding.ASCII.GetString(cmprBuf);
                    isDstCompressed = string.Equals(cmpr, "DST ", StringComparison.Ordinal);
                }
            }

            if (nextSubPos < subPayloadStart || nextSubPos > propEnd)
            {
                break;
            }

            stream.Position = nextSubPos;
        }
    }

    private static int ReadExact(Stream stream, Span<byte> buffer)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = stream.Read(buffer.Slice(totalRead));
            if (read == 0)
            {
                break;
            }

            totalRead += read;
        }

        return totalRead;
    }

    private sealed class MemoryId3FileAbstraction : TagLib.File.IFileAbstraction
    {
        private readonly byte[] _data;
        private readonly int _length;

        public MemoryId3FileAbstraction(string name, byte[] data, int length)
        {
            Name = name;
            _data = data;
            _length = length;
        }

        public string Name { get; }

        public Stream ReadStream => new MemoryStream(_data, 0, _length, writable: false);

        public Stream WriteStream => throw new NotSupportedException();

        public void CloseStream(Stream stream)
        {
            stream.Dispose();
        }
    }
}
