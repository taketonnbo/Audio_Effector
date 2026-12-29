using System;
using System.Buffers;
using System.IO;
using System.Security.Cryptography;
using AudioEffector.Application.Common;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Infrastructure.Library;

/// <summary>
/// 大容量ハイレゾ FLAC / DSD でも 1 曲あたり数 ms 以内で計算でき、
/// 先頭 ID3v2 / 末尾 ID3v1 タグ書き換えの影響を受けにくい高速パーシャルハッシュ計算器
/// </summary>
public sealed class FastAudioContentHashCalculator : IAudioContentHashCalculator
{
    /// <summary>
    /// 共有シングルトンインスタンス
    /// </summary>
    public static FastAudioContentHashCalculator Instance { get; } = new();

    /// <summary>
    /// 1 チャンクあたりの読み取りサイズ（64 KiB）
    /// </summary>
    public const int CHUNK_SIZE_BYTES = 64 * 1024;

    /// <summary>
    /// サンプリングするチャンク数（音声データ領域の 25% / 50% / 75% 付近の 3 箇所）
    /// </summary>
    public const int SAMPLE_CHUNK_COUNT = 3;

    private const int ID3V2_HEADER_SIZE = 10;
    private const int ID3V1_TAG_SIZE = 128;

    /// <inheritdoc />
    public AudioContentHash? ComputeHash(AudioPath filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath.Value) || !File.Exists(filePath.Value))
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(
                filePath.Value,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: CHUNK_SIZE_BYTES,
                options: FileOptions.RandomAccess);

            long fileLength = stream.Length;
            if (fileLength <= 0)
            {
                return null;
            }

            (long dataStart, long dataLength) = ResolveAudioPayloadRange(stream, fileLength);
            if (dataLength <= 0)
            {
                dataStart = 0;
                dataLength = fileLength;
            }

            byte[] buffer = ArrayPool<byte>.Shared.Rent(CHUNK_SIZE_BYTES);
            try
            {
                using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

                // 音声データ領域長をハッシュに含め、サイズが異なる別ファイルとの衝突を防ぐ
                Span<byte> lengthBytes = stackalloc byte[sizeof(long)];
                BitConverter.TryWriteBytes(lengthBytes, dataLength);
                hasher.AppendData(lengthBytes);

                long fullSampleBytes = (long)CHUNK_SIZE_BYTES * SAMPLE_CHUNK_COUNT;
                if (dataLength <= fullSampleBytes)
                {
                    stream.Seek(dataStart, SeekOrigin.Begin);
                    long remaining = dataLength;
                    while (remaining > 0)
                    {
                        int toRead = (int)Math.Min(CHUNK_SIZE_BYTES, remaining);
                        int read = ReadFully(stream, buffer, toRead);
                        if (read <= 0)
                        {
                            break;
                        }

                        hasher.AppendData(buffer, 0, read);
                        remaining -= read;
                    }
                }
                else
                {
                    long maxOffset = dataStart + dataLength - CHUNK_SIZE_BYTES;
                    for (int i = 1; i <= SAMPLE_CHUNK_COUNT; i++)
                    {
                        // 音声データ領域の中央付近（25%, 50%, 75%）を中心に 64KB ずつサンプリング
                        double ratio = i / (double)(SAMPLE_CHUNK_COUNT + 1);
                        long offset = dataStart + (long)(dataLength * ratio) - (CHUNK_SIZE_BYTES / 2);
                        offset = Math.Clamp(offset, dataStart, maxOffset);

                        stream.Seek(offset, SeekOrigin.Begin);
                        int read = ReadFully(stream, buffer, CHUNK_SIZE_BYTES);
                        if (read > 0)
                        {
                            hasher.AppendData(buffer, 0, read);
                        }
                    }
                }

                byte[] digest = hasher.GetHashAndReset();
                return AudioContentHash.From(Convert.ToHexString(digest).ToLowerInvariant());
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
        catch
        {
            return null;
        }
    }

    private static (long Start, long Length) ResolveAudioPayloadRange(FileStream stream, long fileLength)
    {
        long start = 0;
        long end = fileLength;

        // 先頭 ID3v2 タグ領域をスキップ（タグ編集・カバーアート埋め込みによるオフセット変動を抑止）
        if (fileLength >= ID3V2_HEADER_SIZE)
        {
            Span<byte> header = stackalloc byte[ID3V2_HEADER_SIZE];
            stream.Seek(0, SeekOrigin.Begin);
            if (stream.Read(header) == ID3V2_HEADER_SIZE
                && header[0] == (byte)'I'
                && header[1] == (byte)'D'
                && header[2] == (byte)'3'
                && (header[6] & 0x80) == 0
                && (header[7] & 0x80) == 0
                && (header[8] & 0x80) == 0
                && (header[9] & 0x80) == 0)
            {
                long tagSize = ((long)header[6] << 21)
                    | ((long)header[7] << 14)
                    | ((long)header[8] << 7)
                    | header[9];
                bool hasFooter = (header[5] & 0x10) != 0;
                long totalTagBytes = ID3V2_HEADER_SIZE + tagSize + (hasFooter ? ID3V2_HEADER_SIZE : 0);
                if (totalTagBytes > 0 && totalTagBytes < fileLength)
                {
                    start = totalTagBytes;
                }
            }
        }

        // 末尾 ID3v1 タグ（128 バイト）を除外
        if (end - start > ID3V1_TAG_SIZE)
        {
            Span<byte> tailMagic = stackalloc byte[3];
            stream.Seek(end - ID3V1_TAG_SIZE, SeekOrigin.Begin);
            if (stream.Read(tailMagic) == 3
                && tailMagic[0] == (byte)'T'
                && tailMagic[1] == (byte)'A'
                && tailMagic[2] == (byte)'G')
            {
                end -= ID3V1_TAG_SIZE;
            }
        }

        return (start, Math.Max(0, end - start));
    }

    private static int ReadFully(FileStream stream, byte[] buffer, int count)
    {
        int totalRead = 0;
        while (totalRead < count)
        {
            int read = stream.Read(buffer, totalRead, count - totalRead);
            if (read <= 0)
            {
                break;
            }

            totalRead += read;
        }

        return totalRead;
    }
}
