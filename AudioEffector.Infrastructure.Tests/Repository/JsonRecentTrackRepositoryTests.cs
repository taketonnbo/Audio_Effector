using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Repository;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Repository;

/// <summary>
/// JsonRecentTrackRepositoryの保存・読み込み・破損JSONフォールバック・削除・クリアを検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class JsonRecentTrackRepositoryTests
{
    /// <summary>
    /// 再生履歴エントリを保存した後に読み込むと、同じ順序・メタデータ・再生日時で復元されることを検証します。
    /// </summary>
    [Fact]
    public async Task RecordPlayedAndGetRecent_有効な履歴エントリ保存時_同じ内容で復元される()
    {
        // Arrange
        string tempPath = Path.Combine(Path.GetTempPath(), $"recent_test_{Guid.NewGuid():N}.json");
        try
        {
            var sut = new JsonRecentTrackRepository(tempPath);
            var playedAt = new DateTime(2026, 9, 11, 21, 15, 0);
            var trackId = TrackId.New();

            // Act
            await sut.RecordPlayedAsync(trackId, playedAt);
            var loaded = await sut.GetRecentAsync();

            // Assert
            Assert.Single(loaded);
            Assert.Equal(trackId, loaded[0].TrackId);
            Assert.Equal(playedAt, loaded[0].PlayedAt);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    /// <summary>
    /// 保存ファイルが破損している場合でも例外を送出せず空リストを返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetRecentAsync_破損したJSONファイルの場合_空リストを返す()
    {
        // Arrange
        string tempPath = Path.Combine(Path.GetTempPath(), $"recent_broken_{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tempPath, "{ broken json");
            var sut = new JsonRecentTrackRepository(tempPath);

            // Act
            var loaded = await sut.GetRecentAsync();

            // Assert
            Assert.Empty(loaded);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    /// <summary>
    /// JSON配列内にnull要素やファイルパス欠損要素が混入していても、不正要素のみスキップし有効な履歴を復元することを検証します。
    /// </summary>
    [Fact]
    public async Task GetRecentAsync_配列内にnull要素が混入している場合_有効な履歴のみ復元される()
    {
        // Arrange
        string tempPath = Path.Combine(Path.GetTempPath(), $"recent_null_item_{Guid.NewGuid():N}.json");
        try
        {
            var validTrackId = TrackId.New();
            string json = $$"""
                [
                  null,
                  {
                    "TrackId": "00000000-0000-0000-0000-000000000000",
                    "PlayedAt": "2026-09-11T21:00:00"
                  },
                  {
                    "TrackId": "{{validTrackId.Value}}",
                    "PlayedAt": "2026-09-11T21:15:00"
                  }
                ]
                """;
            File.WriteAllText(tempPath, json);
            var sut = new JsonRecentTrackRepository(tempPath);

            // Act
            var loaded = await sut.GetRecentAsync();

            // Assert
            Assert.Single(loaded);
            Assert.Equal(validTrackId, loaded[0].TrackId);
            Assert.Equal(new DateTime(2026, 9, 11, 21, 15, 0), loaded[0].PlayedAt);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    /// <summary>
    /// RemoveAsync と ClearAsync および maxCount 上限指定が期待どおり動作することを検証します。
    /// </summary>
    [Fact]
    public async Task RecordRemoveClearAsync_上限指定と削除および全消去_正しく反映される()
    {
        // Arrange
        string tempPath = Path.Combine(Path.GetTempPath(), $"recent_ops_{Guid.NewGuid():N}.json");
        try
        {
            var sut = new JsonRecentTrackRepository(tempPath);
            var id1 = TrackId.New();
            var id2 = TrackId.New();
            var id3 = TrackId.New();
            var baseTime = new DateTime(2026, 9, 11, 20, 0, 0);

            // Act
            await sut.RecordPlayedAsync(id1, baseTime, maxCount: 2);
            await sut.RecordPlayedAsync(id2, baseTime.AddMinutes(1), maxCount: 2);
            var afterTrim = await sut.RecordPlayedAsync(id3, baseTime.AddMinutes(2), maxCount: 2);
            var afterRemove = await sut.RemoveAsync(id2);
            await sut.ClearAsync();
            var afterClear = await sut.GetRecentAsync();

            // Assert
            Assert.Equal(2, afterTrim.Count);
            Assert.Equal(id3, afterTrim[0].TrackId);
            Assert.Equal(id2, afterTrim[1].TrackId);
            Assert.Single(afterRemove);
            Assert.Equal(id3, afterRemove[0].TrackId);
            Assert.Empty(afterClear);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }
}
