using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using Moq;
using Xunit;

namespace AudioEffector.Application.Tests.ApplicationServices;

/// <summary>
/// <see cref="PlaylistApplicationService"/> の Undo / Redo 用内部復元ヘルパー（同一 ID 復元・オフライン曲位置維持・重複除外）を検証する単体テストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class PlaylistApplicationServiceUndoRedoTests
{
    /// <summary>
    /// RestorePlaylistSnapshotAsync が同一 ID・名称・トラック順・作成更新日時で保存およびイベント発行することを検証します
    /// </summary>
    [Fact]
    public async Task RestorePlaylistSnapshotAsync_同一IDとトラック順と日時で復元されること()
    {
        // Arrange
        var store = new Dictionary<PlaylistId, UserPlaylist>();
        var repo = CreateInMemoryPlaylistRepo(store);
        var eventBus = new Mock<IEventBus>();
        var trackRepo = new Mock<ITrackRepository>();
        var sut = new PlaylistApplicationService(repo.Object, trackRepo.Object, eventBus.Object);

        var t1 = TrackId.New();
        var t2 = TrackId.New();
        var created = new DateTime(2026, 1, 10, 12, 0, 0, DateTimeKind.Utc);
        var updated = new DateTime(2026, 2, 10, 12, 0, 0, DateTimeKind.Utc);
        var snapshot = new UserPlaylist(PlaylistId.New(), "お気に入りリスト", [t1, t2], created, updated);

        // Act
        UserPlaylist restored = await sut.RestorePlaylistSnapshotAsync(snapshot);

        // Assert
        Assert.Equal(snapshot.Id, restored.Id);
        Assert.Equal("お気に入りリスト", restored.Name);
        Assert.Equal(new[] { t1, t2 }, restored.TrackIds);
        Assert.Equal(created, restored.CreatedAt);
        Assert.Equal(updated, restored.UpdatedAt);
        Assert.True(store.ContainsKey(snapshot.Id));
        eventBus.Verify(b => b.PublishAsync(It.IsAny<IApplicationEvent>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// RestoreTrackEntriesAsync がオフライン曲を含む元位置へ重複なく再挿入し、対象不存在時は null を返すことを検証します
    /// </summary>
    [Fact]
    public async Task RestoreTrackEntriesAsync_元位置へ重複なく復元しオフライン曲を維持すること()
    {
        // Arrange
        var t1 = TrackId.New();
        var tOffline = TrackId.New();
        var t3 = TrackId.New();
        var playlist = new UserPlaylist(PlaylistId.New(), "通勤用", [t1, t3]);
        var store = new Dictionary<PlaylistId, UserPlaylist> { [playlist.Id] = playlist };
        var repo = CreateInMemoryPlaylistRepo(store);
        var eventBus = new Mock<IEventBus>();
        var trackRepo = new Mock<ITrackRepository>();
        var sut = new PlaylistApplicationService(repo.Object, trackRepo.Object, eventBus.Object);

        // Act: 1 番目へオフライン曲を再挿入＋既存 t1 は重複スキップ
        UserPlaylist? updated = await sut.RestoreTrackEntriesAsync(playlist.Id, [(1, tOffline), (0, t1)]);

        // Assert
        Assert.NotNull(updated);
        Assert.Equal(new[] { t1, tOffline, t3 }, updated!.TrackIds);

        // Act: 存在しないプレイリスト
        UserPlaylist? missing = await sut.RestoreTrackEntriesAsync(PlaylistId.New(), [(0, tOffline)]);
        Assert.Null(missing);
    }

    private static Mock<IPlaylistRepository> CreateInMemoryPlaylistRepo(Dictionary<PlaylistId, UserPlaylist> store)
    {
        var repo = new Mock<IPlaylistRepository>();
        repo.Setup(r => r.SaveAsync(It.IsAny<UserPlaylist>(), It.IsAny<CancellationToken>()))
            .Callback<UserPlaylist, CancellationToken>((p, _) => store[p.Id] = p)
            .Returns(Task.CompletedTask);
        repo.Setup(r => r.UpdateAsync(It.IsAny<PlaylistId>(), It.IsAny<Func<UserPlaylist, bool>>(), It.IsAny<CancellationToken>()))
            .Returns<PlaylistId, Func<UserPlaylist, bool>, CancellationToken>((id, update, _) =>
            {
                if (!store.TryGetValue(id, out UserPlaylist? current))
                {
                    return Task.FromResult<UserPlaylist?>(null);
                }

                update(current);
                return Task.FromResult<UserPlaylist?>(current);
            });
        return repo;
    }
}
