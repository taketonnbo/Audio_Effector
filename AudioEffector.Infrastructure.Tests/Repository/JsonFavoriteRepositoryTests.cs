using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Repository;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Repository;

/// <summary>
/// JsonFavoriteRepositoryのメタデータベース永続化、旧形式後方互換マイグレーション、および破損JSON耐性を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class JsonFavoriteRepositoryTests : IDisposable
{
    private readonly string _tempDirectory;
    private readonly string _testFilePath;

    public JsonFavoriteRepositoryTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "AudioEffectorTests_Favorite", Guid.NewGuid().ToString());
        Directory.CreateDirectory(_tempDirectory);
        _testFilePath = Path.Combine(_tempDirectory, "favorites.json");
    }

    private JsonFavoriteRepository CreateSut() => new(_testFilePath);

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

    private static Track CreateSampleTrack(
        string title = "Midnight City",
        string artist = "M83",
        string album = "Hurry Up, We're Dreaming",
        uint trackNumber = 2,
        double durationSeconds = 243.5,
        string filePath = @"D:\Music\M83\02_Midnight_City.flac")
    {
        return new Track
        {
            Title = title,
            Artist = artist,
            Album = album,
            TrackNumber = trackNumber,
            Duration = TimeSpan.FromSeconds(durationSeconds),
            FilePath = filePath
        };
    }

    /// <summary>
    /// TrackId と AddedAt が JSON オブジェクト配列として保存され、別インスタンスから正しく復元されることを検証します。
    /// </summary>
    [Fact]
    public async Task AddAsync_新スキーマ保存と別インスタンス再読込_TrackIdとAddedAtが正しく永続化および復元されること()
    {
        // Arrange
        var addedAt = new DateTime(2026, 11, 22, 23, 50, 0, DateTimeKind.Local);
        var track = CreateSampleTrack(title: "夜に駆ける", artist: "YOASOBI", album: "THE BOOK");
        var entry = FavoriteTrackEntry.FromTrack(track, addedAt);

        using (var initialSut = CreateSut())
        {
            await initialSut.SaveAllAsync([entry]);
        }

        // Act
        string rawJson = await File.ReadAllTextAsync(_testFilePath);
        using var document = JsonDocument.Parse(rawJson);
        using var reloadedSut = CreateSut();
        var reloaded = await reloadedSut.GetAllAsync();

        // Assert
        Assert.Equal(JsonValueKind.Array, document.RootElement.ValueKind);
        var jsonObj = document.RootElement[0];
        Assert.Equal(track.Id.Value, jsonObj.GetProperty("TrackId").GetGuid());
        Assert.True(jsonObj.TryGetProperty("AddedAt", out _));
        Assert.False(jsonObj.TryGetProperty("LastKnownFilePath", out _));

        Assert.Single(reloaded);
        Assert.Equal(track.Id, reloaded[0].TrackId);
        Assert.Equal(addedAt, reloaded[0].AddedAt);
    }

    /// <summary>
    /// 同一 TrackId を重複登録した場合、二重登録されず 1 件のまま維持されることを検証します。
    /// </summary>
    [Fact]
    public async Task AddAsync_同一TrackIdの重複登録_二重登録されず1件のまま維持されること()
    {
        // Arrange
        using var sut = CreateSut();
        var trackId = TrackId.New();

        // Act
        await sut.AddAsync(trackId);
        await sut.AddAsync(trackId);
        var all = await sut.GetAllAsync();

        // Assert
        Assert.Single(all);
        Assert.Equal(trackId, all[0].TrackId);
    }

    /// <summary>
    /// 登録済み楽曲を TrackId で ContainsAsync および RemoveAsync に渡して判定・削除できることを検証します。
    /// </summary>
    [Fact]
    public async Task ContainsAsyncおよびRemoveAsync_登録済みTrackId指定_判定および削除できること()
    {
        // Arrange
        using var sut = CreateSut();
        var trackId = TrackId.New();
        await sut.AddAsync(trackId);

        // Act
        bool containsBeforeRemove = await sut.ContainsAsync(trackId);
        await sut.RemoveAsync(trackId);
        bool containsAfterRemove = await sut.ContainsAsync(trackId);
        var remaining = await sut.GetAllAsync();

        // Assert
        Assert.True(containsBeforeRemove);
        Assert.False(containsAfterRemove);
        Assert.Empty(remaining);
    }

    /// <summary>
    /// 未登録のトラックを削除しようとした場合、例外をスローせず安全に完了することを検証します。
    /// </summary>
    [Fact]
    public async Task RemoveAsync_未登録のトラック削除_例外をスローせず安全に完了すること()
    {
        // Arrange
        using var sut = CreateSut();
        var unregisteredId = TrackId.New();

        // Act
        var exception = await Record.ExceptionAsync(() => sut.RemoveAsync(unregisteredId));

        // Assert
        Assert.Null(exception);
    }

    /// <summary>
    /// 旧JsonFavoriteRepositoryが保存したGuid配列形式が存在してもクラッシュせず安全にスキップされることを検証します。
    /// </summary>
    [Fact]
    public async Task GetAllAsync_旧Guid配列JSONの読込_クラッシュせず安全に空リストとして扱われること()
    {
        // Arrange
        var legacyGuidJson = JsonSerializer.Serialize(new[] { Guid.NewGuid(), Guid.NewGuid() });
        await File.WriteAllTextAsync(_testFilePath, legacyGuidJson);
        using var sut = CreateSut();

        // Act
        var entries = await sut.GetAllAsync();

        // Assert
        Assert.Empty(entries);
    }

    /// <summary>
    /// 保存先ファイルが存在しない初期状態で、GetAllAsyncが空のリストを返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetAllAsync_初期状態_空のリストを返すこと()
    {
        // Arrange
        using var sut = CreateSut();

        // Act
        var actual = await sut.GetAllAsync();

        // Assert
        Assert.Empty(actual);
    }

    /// <summary>
    /// 破損したJSONファイルや空ファイルが存在する場合でも、例外をスローせず空コレクションとして安全に起動することを検証します。
    /// </summary>
    [Theory]
    [InlineData("{ broken favorite json }")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{\"unexpected\": true}")]
    public async Task GetAllAsync_破損JSONや空ファイルの場合_エラーにならず空リストで起動すること(string invalidContent)
    {
        // Arrange
        await File.WriteAllTextAsync(_testFilePath, invalidContent);
        using var sut = CreateSut();

        // Act
        var actual = await sut.GetAllAsync();

        // Assert
        Assert.Empty(actual);
    }

    /// <summary>
    /// 未ロード状態からSaveAllAsyncを呼び出した際、重複排除したうえで既存ファイルを上書き保存できることを検証します。
    /// </summary>
    [Fact]
    public async Task SaveAllAsync_未ロード状態からの一括保存_重複排除され全件上書き保存されること()
    {
        // Arrange
        await File.WriteAllTextAsync(_testFilePath, JsonSerializer.Serialize(new[] { @"C:\Legacy\Old.mp3" }));
        using var sut = CreateSut();
        var id1 = TrackId.New();
        var id2 = TrackId.New();
        var t1 = new FavoriteTrackEntry(id1);
        var t1Duplicate = new FavoriteTrackEntry(id1);
        var t2 = new FavoriteTrackEntry(id2);

        // Act
        await sut.SaveAllAsync([t1, t1Duplicate, t2]);
        using var reloadedSut = CreateSut();
        var reloaded = await reloadedSut.GetAllAsync();

        // Assert
        Assert.Equal(2, reloaded.Count);
        Assert.Equal(id1, reloaded[0].TrackId);
        Assert.Equal(id2, reloaded[1].TrackId);
    }

    /// <summary>
    /// キャンセル済みトークンで初回読み込みが中断された場合、OperationCanceledExceptionが再スローされ、次回読み込みで既存データが保持されることを検証します。
    /// </summary>
    [Fact]
    public async Task GetAllAsync_初回読込キャンセル後_OperationCanceledExceptionが再スローされ既存お気に入りが保護されること()
    {
        // Arrange
        var existingId = TrackId.New();
        using (var seedSut = CreateSut())
        {
            await seedSut.AddAsync(existingId);
        }

        using var sut = CreateSut();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act & Assert 1: キャンセル時は例外を再スロー
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sut.GetAllAsync(cts.Token));

        // Act & Assert 2: 次回通常読み込みで既存データが失われず取得できること
        var reloaded = await sut.GetAllAsync();
        Assert.Single(reloaded);
        Assert.Equal(existingId, reloaded[0].TrackId);
    }

    /// <summary>
    /// 一時的なファイルロック中にAddAsyncが呼ばれても既存ファイルが上書き破壊されず、ロック解除後に既存データが復元されることを検証します。
    /// </summary>
    [Fact]
    public async Task AddAsync_一時的ファイルロック中_既存お気に入りファイルが上書き消滅しないこと()
    {
        // Arrange
        var existingId = TrackId.New();
        using (var seedSut = CreateSut())
        {
            await seedSut.AddAsync(existingId);
        }

        using var sut = CreateSut();
        using (new FileStream(_testFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            // Act: ロック中に読み込み・追加を試行
            var duringLock = await sut.GetAllAsync();
            await sut.AddAsync(TrackId.New());
            Assert.Empty(duringLock);
        }

        // Assert: ロック解除後に再試行すると既存データがそのまま残っていること
        var afterUnlock = await sut.GetAllAsync();
        Assert.Single(afterUnlock);
        Assert.Equal(existingId, afterUnlock[0].TrackId);
    }

    /// <summary>
    /// Dispose後に各メソッドを呼び出した場合、ObjectDisposedExceptionがスローされることを検証します。
    /// </summary>
    [Fact]
    public async Task Dispose後_メソッド呼び出し_ObjectDisposedExceptionがスローされること()
    {
        // Arrange
        var sut = CreateSut();
        sut.Dispose();
        var trackId = TrackId.New();
        var entry = new FavoriteTrackEntry(trackId);

        // Act & Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => sut.GetAllAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => sut.AddAsync(trackId));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => sut.RemoveAsync(trackId));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => sut.SaveAllAsync([entry]));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => sut.ContainsAsync(trackId));
    }
}
