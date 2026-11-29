using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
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
    /// Save で保存したタグデータが、別インスタンスからの Load で正しく復元されることを検証します。
    /// </summary>
    [Fact]
    public void SaveAndLoad_タグデータを保存した場合_別インスタンスから正しく復元されること()
    {
        // Arrange
        string filePath = Path.Combine(_tempDirectory, "TrackTags.json");
        var writer = new JsonTagRepository(filePath);
        var sut = new JsonTagRepository(filePath);
        var data = new TrackTagData();
        data.AddTag(@"C:\Music\a.flac", "#Chill");
        data.AddTag(@"C:\Music\a.flac", "Night");
        data.AddTag(@"C:\Music\b.mp3", "Drive");

        // Act
        writer.Save(data);
        TrackTagData loaded = sut.Load();

        // Assert
        Assert.True(File.Exists(filePath));
        Assert.Equal(["Chill", "Night"], loaded.GetTags(@"C:\Music\a.flac"));
        Assert.Equal(["Drive"], loaded.GetTags(@"C:\Music\b.mp3"));
    }

    /// <summary>
    /// JSON ファイルが存在しない場合および破損している場合でも、例外を送出せず空のデータを返すことを検証します。
    /// </summary>
    [Fact]
    public void Load_ファイル未存在および破損JSONの場合_空のTrackTagDataを返すこと()
    {
        // Arrange
        string filePath = Path.Combine(_tempDirectory, "corrupt_tags.json");
        var sut = new JsonTagRepository(filePath);

        // Act
        TrackTagData whenMissing = sut.Load();
        File.WriteAllText(filePath, "{ invalid json");
        TrackTagData whenCorrupt = sut.Load();

        // Assert
        Assert.Empty(whenMissing.TrackTags);
        Assert.Empty(whenCorrupt.TrackTags);
    }

    /// <summary>
    /// 同一 TrackTags.json を参照する 2 インスタンス間で、一方の更新後に他方が自動リロードで最新データを取得できることを検証します。
    /// </summary>
    [Fact]
    public void Update_2インスタンス間更新_他方が自動リロードで最新データを取得できること()
    {
        // Arrange
        string filePath = Path.Combine(_tempDirectory, "TrackTags.json");
        var writer = new JsonTagRepository(filePath);
        var sut = new JsonTagRepository(filePath);
        Assert.Empty(sut.Load().TrackTags);

        // Act
        writer.Update(d => d.AddTag(@"C:\Music\sync.flac", "Study"));
        TrackTagData actual = sut.Load();

        // Assert
        Assert.Equal(["Study"], actual.GetTags(@"C:\Music\sync.flac"));
    }

    /// <summary>
    /// 複数インスタンスから同一 TrackTags.json へ並行更新しても、ロストアップデートや破損が発生しないことを検証します。
    /// </summary>
    [Fact]
    public async Task Update_複数インスタンスからの並行書き込み_全タグが欠損なく保存されること()
    {
        // Arrange
        string filePath = Path.Combine(_tempDirectory, "concurrent_tags.json");
        const int totalWrites = 12;

        // Act
        Task[] tasks = Enumerable.Range(0, totalWrites).Select(i => Task.Run(() =>
        {
            var repo = new JsonTagRepository(filePath);
            repo.Update(d => d.AddTag($@"C:\Music\track_{i:D2}.flac", $"Tag_{i:D2}"));
        })).ToArray();

        await Task.WhenAll(tasks);

        var sut = new JsonTagRepository(filePath);
        TrackTagData actual = sut.Load();

        // Assert
        Assert.Equal(totalWrites, actual.TrackTags.Count);
        for (int i = 0; i < totalWrites; i++)
        {
            Assert.Equal([$"Tag_{i:D2}"], actual.GetTags($@"C:\Music\track_{i:D2}.flac"));
        }
    }

    /// <summary>
    /// DataDirectoryProvider の保存先ディレクトリが動的変更された際、新しいディレクトリ配下の TrackTags.json へ追従することを検証します。
    /// </summary>
    [Fact]
    public void LoadAndSave_データディレクトリ変更時_新しい保存先へ動的追従すること()
    {
        // Arrange
        string dirA = Path.Combine(_tempDirectory, "dirA");
        string dirB = Path.Combine(_tempDirectory, "dirB");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);
        var provider = new DataDirectoryProvider(dirA);
        var sut = new JsonTagRepository(provider);

        // Act
        sut.Update(d => d.AddTag(@"C:\Music\a.flac", "DirATag"));
        provider.UpdateDataDirectory(dirB);
        TrackTagData inDirB = sut.Load();
        sut.Update(d => d.AddTag(@"C:\Music\b.flac", "DirBTag"));

        // Assert
        Assert.Empty(inDirB.TrackTags);
        Assert.True(File.Exists(Path.Combine(dirA, "TrackTags.json")));
        Assert.True(File.Exists(Path.Combine(dirB, "TrackTags.json")));
        Assert.Equal(["DirBTag"], sut.Load().GetTags(@"C:\Music\b.flac"));
    }
}
