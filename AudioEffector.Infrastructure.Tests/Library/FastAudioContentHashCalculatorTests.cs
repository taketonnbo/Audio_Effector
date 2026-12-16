using System;
using System.IO;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Library;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Library;

[Trait("Category", "Integration")]
public class FastAudioContentHashCalculatorTests : IDisposable
{
    private readonly string _tempDir;

    public FastAudioContentHashCalculatorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffectorHashTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// 同一音声ファイルを別フォルダへ移動・リネームしても同じAudioContentHashが算出されることを検証します。
    /// </summary>
    [Fact]
    public void ComputeHash_ファイル移動およびリネーム後_同一のAudioContentHashを返すこと()
    {
        // Arrange
        var sut = new FastAudioContentHashCalculator();
        byte[] payload = CreateDeterministicAudioBytes(512 * 1024, seed: 42);
        string originalPath = Path.Combine(_tempDir, "original.flac");
        string movedDir = Path.Combine(_tempDir, "moved");
        Directory.CreateDirectory(movedDir);
        string movedPath = Path.Combine(movedDir, "renamed.flac");

        File.WriteAllBytes(originalPath, payload);
        AudioContentHash? hashBefore = sut.ComputeHash(AudioPath.Create(originalPath));

        // Act
        File.Move(originalPath, movedPath);
        AudioContentHash? hashAfter = sut.ComputeHash(AudioPath.Create(movedPath));

        // Assert
        Assert.NotNull(hashBefore);
        Assert.Equal(hashBefore, hashAfter);
    }

    /// <summary>
    /// 先頭ID3v2タグや末尾ID3v1タグが書き換わっても音声データ領域が同一であれば同じAudioContentHashを返すことを検証します。
    /// </summary>
    [Fact]
    public void ComputeHash_ID3v2およびID3v1タグ変更前後_音声データ同一なら同じハッシュを返すこと()
    {
        // Arrange
        var sut = new FastAudioContentHashCalculator();
        byte[] audioPayload = CreateDeterministicAudioBytes(400 * 1024, seed: 7);

        string fileWithSmallTag = Path.Combine(_tempDir, "tag_v1.mp3");
        string fileWithLargeTag = Path.Combine(_tempDir, "tag_v2.mp3");

        WriteWithId3Tags(fileWithSmallTag, id3v2BodySize: 256, audioPayload, includeId3v1: false);
        WriteWithId3Tags(fileWithLargeTag, id3v2BodySize: 8192, audioPayload, includeId3v1: true);

        // Act
        AudioContentHash? hash1 = sut.ComputeHash(AudioPath.Create(fileWithSmallTag));
        AudioContentHash? hash2 = sut.ComputeHash(AudioPath.Create(fileWithLargeTag));

        // Assert
        Assert.NotNull(hash1);
        Assert.Equal(hash1, hash2);
    }

    /// <summary>
    /// 異なる音声データを持つファイル同士では異なるAudioContentHashが算出されることを検証します。
    /// </summary>
    [Fact]
    public void ComputeHash_異なる音声データ_異なるAudioContentHashを返すこと()
    {
        // Arrange
        var sut = new FastAudioContentHashCalculator();
        string fileA = Path.Combine(_tempDir, "a.flac");
        string fileB = Path.Combine(_tempDir, "b.flac");
        File.WriteAllBytes(fileA, CreateDeterministicAudioBytes(300 * 1024, seed: 1));
        File.WriteAllBytes(fileB, CreateDeterministicAudioBytes(300 * 1024, seed: 2));

        // Act
        AudioContentHash? hashA = sut.ComputeHash(AudioPath.Create(fileA));
        AudioContentHash? hashB = sut.ComputeHash(AudioPath.Create(fileB));

        // Assert
        Assert.NotNull(hashA);
        Assert.NotNull(hashB);
        Assert.NotEqual(hashA, hashB);
    }

    /// <summary>
    /// 存在しないファイルや0バイトファイルに対してnullを安全に返すことを検証します。
    /// </summary>
    [Fact]
    public void ComputeHash_存在しないファイルまたは空ファイル_nullを返すこと()
    {
        // Arrange
        var sut = new FastAudioContentHashCalculator();
        string missingPath = Path.Combine(_tempDir, "missing.mp3");
        string emptyPath = Path.Combine(_tempDir, "empty.mp3");
        File.WriteAllBytes(emptyPath, Array.Empty<byte>());

        // Act
        AudioContentHash? missingHash = sut.ComputeHash(AudioPath.Create(missingPath));
        AudioContentHash? emptyHash = sut.ComputeHash(AudioPath.Create(emptyPath));

        // Assert
        Assert.Null(missingHash);
        Assert.Null(emptyHash);
    }

    private static byte[] CreateDeterministicAudioBytes(int length, int seed)
    {
        var random = new Random(seed);
        var bytes = new byte[length];
        random.NextBytes(bytes);
        return bytes;
    }

    private static void WriteWithId3Tags(string path, int id3v2BodySize, byte[] audioPayload, bool includeId3v1)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        // ID3v2.3 ヘッダ（10バイト + synchsafe サイズ）
        byte[] header = new byte[10];
        header[0] = (byte)'I';
        header[1] = (byte)'D';
        header[2] = (byte)'3';
        header[3] = 3;
        header[6] = (byte)((id3v2BodySize >> 21) & 0x7F);
        header[7] = (byte)((id3v2BodySize >> 14) & 0x7F);
        header[8] = (byte)((id3v2BodySize >> 7) & 0x7F);
        header[9] = (byte)(id3v2BodySize & 0x7F);
        fs.Write(header);

        byte[] tagBody = new byte[id3v2BodySize];
        Array.Fill(tagBody, (byte)0x41);
        fs.Write(tagBody);
        fs.Write(audioPayload);

        if (includeId3v1)
        {
            byte[] id3v1 = new byte[128];
            id3v1[0] = (byte)'T';
            id3v1[1] = (byte)'A';
            id3v1[2] = (byte)'G';
            fs.Write(id3v1);
        }
    }
}
