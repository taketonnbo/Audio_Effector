using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Repository;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Repository;

/// <summary>
/// <see cref="JsonTagRepository"/> の永続化・復元・鮮度検知・並行書き込み・データディレクトリ動的追従を検証するテストクラス
/// </summary>
public sealed class JsonTagRepositoryTests : IDisposable
{
    private readonly string _tempDirectory;

    public JsonTagRepositoryTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "AudioEffectorTests_TagRepo", Guid.NewGuid().ToString("N"));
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
            // クリーンアップ失敗は無視
        }
    }

    /// <summary>
    /// AddTagAsync で保存したタグデータが、別インスタンスからの GetTagsByTrackIdAsync / GetAllTagAssignmentsAsync で正しく復元されることを検証します。
    /// </summary>
    [Fact]
    public async Task AddTagAndGetTags_タグデータを保存した場合_別インスタンスから正しく復元されること()
    {
        // Arrange
        string filePath = Path.Combine(_tempDirectory, "TrackTags.json");
        var writer = new JsonTagRepository(filePath);
        var sut = new JsonTagRepository(filePath);
        var trackIdA = TrackId.New();
        var trackIdB = TrackId.New();

        // Act
        await writer.AddTagAsync(trackIdA, "#Chill");
        await writer.AddTagAsync(trackIdA, "Night");
        await writer.AddTagAsync(trackIdB, "Drive");
        var tagsA = await sut.GetTagsByTrackIdAsync(trackIdA);
        var tagsB = await sut.GetTagsByTrackIdAsync(trackIdB);
        var all = await sut.GetAllTagAssignmentsAsync();

        // Assert
        Assert.True(File.Exists(filePath));
        string rawJson = File.ReadAllText(filePath);
        Assert.Contains($"\"SchemaVersion\": {JsonTagRepository.CurrentSchemaVersion}", rawJson, StringComparison.Ordinal);
        Assert.Equal(["Chill", "Night"], tagsA);
        Assert.Equal(["Drive"], tagsB);
        Assert.Equal(2, all.Count);
    }

    /// <summary>
    /// JSON ファイルが存在しない場合および破損している場合でも、例外を送出せず空のデータを返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetAllTagAssignmentsAsync_ファイル未存在および破損JSONの場合_空の辞書を返すこと()
    {
        // Arrange
        string filePath = Path.Combine(_tempDirectory, "corrupt_tags.json");
        var sut = new JsonTagRepository(filePath);

        // Act
        var whenMissing = await sut.GetAllTagAssignmentsAsync();
        File.WriteAllText(filePath, "{ invalid json");
        var whenCorrupt = await sut.GetAllTagAssignmentsAsync();

        // Assert
        Assert.Empty(whenMissing);
        Assert.Empty(whenCorrupt);
    }

    /// <summary>
    /// 同一 TrackTags.json を参照する 2 インスタンス間で、一方の更新後に他方が自動リロードで最新データを取得できることを検証します。
    /// </summary>
    [Fact]
    public async Task AddTagAsync_2インスタンス間更新_他方が自動リロードで最新データを取得できること()
    {
        // Arrange
        string filePath = Path.Combine(_tempDirectory, "TrackTags.json");
        var writer = new JsonTagRepository(filePath);
        var sut = new JsonTagRepository(filePath);
        Assert.Empty(await sut.GetAllTagAssignmentsAsync());

        var syncTrackId = TrackId.New();

        // Act
        await writer.AddTagAsync(syncTrackId, "Study");
        var actual = await sut.GetTagsByTrackIdAsync(syncTrackId);

        // Assert
        Assert.Equal(["Study"], actual);
    }

    /// <summary>
    /// 複数インスタンスから同一 TrackTags.json へ並行更新しても、ロストアップデートや破損が発生しないことを検証します。
    /// </summary>
    [Fact]
    public async Task AddTagAsync_複数インスタンスからの並行書き込み_全タグが欠損なく保存されること()
    {
        // Arrange
        string filePath = Path.Combine(_tempDirectory, "concurrent_tags.json");
        const int totalWrites = 12;
        TrackId[] trackIds = Enumerable.Range(0, totalWrites).Select(_ => TrackId.New()).ToArray();

        // Act
        Task[] tasks = Enumerable.Range(0, totalWrites).Select(i => Task.Run(async () =>
        {
            var repo = new JsonTagRepository(filePath);
            await repo.AddTagAsync(trackIds[i], $"Tag_{i:D2}");
        })).ToArray();

        await Task.WhenAll(tasks);

        var sut = new JsonTagRepository(filePath);
        var actual = await sut.GetAllTagAssignmentsAsync();

        // Assert
        Assert.Equal(totalWrites, actual.Count);
        for (int i = 0; i < totalWrites; i++)
        {
            Assert.Equal([$"Tag_{i:D2}"], actual[trackIds[i]]);
        }
    }

    /// <summary>
    /// DataDirectoryProvider の保存先ディレクトリが動的変更された際、新しいディレクトリ配下の TrackTags.json へ追従することを検証します。
    /// </summary>
    [Fact]
    public async Task AddTagAndGetTags_データディレクトリ変更時_新しい保存先へ動的追従すること()
    {
        // Arrange
        string dirA = Path.Combine(_tempDirectory, "dirA");
        string dirB = Path.Combine(_tempDirectory, "dirB");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);
        var provider = new DataDirectoryProvider(dirA);
        var sut = new JsonTagRepository(provider);

        var trackIdA = TrackId.New();
        var trackIdB = TrackId.New();

        // Act
        await sut.AddTagAsync(trackIdA, "DirATag");
        provider.UpdateDataDirectory(dirB);
        var inDirB = await sut.GetAllTagAssignmentsAsync();
        await sut.AddTagAsync(trackIdB, "DirBTag");

        // Assert
        Assert.Empty(inDirB);
        Assert.True(File.Exists(Path.Combine(dirA, "TrackTags.json")));
        Assert.True(File.Exists(Path.Combine(dirB, "TrackTags.json")));
        Assert.Equal(["DirBTag"], await sut.GetTagsByTrackIdAsync(trackIdB));
    }
}
