using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.ViewModels;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="SidebarPlaylistSelector"/> および <see cref="SidebarPlaylistItemViewModel"/> の単体テストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class SidebarPlaylistSelectorTests
{
    private static UserPlaylist CreatePlaylist(string name, DateTime updatedAt, int trackCount = 0)
    {
        var trackIds = Enumerable.Range(0, trackCount)
            .Select(_ => TrackId.New())
            .ToList();
        return new UserPlaylist(PlaylistId.New(), name, trackIds, updatedAt.AddDays(-1), updatedAt);
    }

    /// <summary>
    /// ピン留め分が登録順で先頭に固定され、残り枠が UpdatedAt 降順（同率は名前昇順）で最大 5 件まで補完され、
    /// 重複除外と残り件数算出が正しく行われることを検証します
    /// </summary>
    [Fact]
    public void Select_ピン留めと未ピン留めが混在する場合_登録順優先と更新日時降順補完で最大5件になること()
    {
        // Arrange
        var baseTime = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var p1 = CreatePlaylist("P1-Oldest", baseTime.AddMinutes(1), trackCount: 2);
        var p2 = CreatePlaylist("P2", baseTime.AddMinutes(2), trackCount: 3);
        var p3 = CreatePlaylist("Tie-B", baseTime.AddMinutes(5), trackCount: 1);
        var p4 = CreatePlaylist("Tie-A", baseTime.AddMinutes(5), trackCount: 4);
        var p5 = CreatePlaylist("P5-Newest", baseTime.AddMinutes(10), trackCount: 5);
        var p6 = CreatePlaylist("P6-Mid", baseTime.AddMinutes(4));
        var p7 = CreatePlaylist("P7-Low", baseTime.AddMinutes(3));
        var deletedId = PlaylistId.New().ToString();

        var all = new[] { p1, p2, p3, p4, p5, p6, p7 };
        var pinned = new[] { p2.Id.ToString(), deletedId, p1.Id.ToString(), p2.Id.ToString().ToUpperInvariant() };

        // Act
        var result = SidebarPlaylistSelector.Select(all, pinned, maxCount: 5);

        // Assert: 先頭 2 件はピン留め登録順（p2, p1）、残り 3 件は更新日時降順・同率名前昇順（p5, p4, p3）
        Assert.Equal(5, result.Entries.Count);
        Assert.Equal(new[] { p2.Id, p1.Id, p5.Id, p4.Id, p3.Id }, result.Entries.Select(e => e.Playlist.Id));
        Assert.Equal(new[] { true, true, false, false, false }, result.Entries.Select(e => e.IsPinned));
        Assert.Equal(2, result.HiddenCount);
        Assert.True(result.HasRemovedPinnedIds);
        Assert.Equal(new[] { p2.Id.ToString(), p1.Id.ToString() }, result.ValidPinnedIds);
    }

    /// <summary>
    /// ピン留め件数が上限（5 件）を超える場合、表示は先頭 5 件に制限される一方で
    /// 6 件目以降の実在ピン留め ID は削除されず保持されることを検証します
    /// </summary>
    [Fact]
    public void Select_ピン留めが上限5件を超える場合_表示は5件で実在ピン留めIDは全て保持されること()
    {
        // Arrange
        var baseTime = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var playlists = Enumerable.Range(1, 6)
            .Select(i => CreatePlaylist($"Playlist {i}", baseTime.AddMinutes(i)))
            .ToList();
        var pinnedIds = playlists.Select(p => p.Id.ToString()).ToList();

        // Act
        var result = SidebarPlaylistSelector.Select(playlists, pinnedIds, maxCount: 5);

        // Assert
        Assert.Equal(5, result.Entries.Count);
        Assert.All(result.Entries, e => Assert.True(e.IsPinned));
        Assert.Equal(1, result.HiddenCount);
        Assert.False(result.HasRemovedPinnedIds);
        Assert.Equal(6, result.ValidPinnedIds.Count);
    }

    /// <summary>
    /// プレイリスト一覧が空の場合、空結果が返り既存ピン留め ID が除去対象として報告されることを検証します
    /// </summary>
    [Fact]
    public void Select_全プレイリストが空の場合_表示0件と削除検知が正しく返ること()
    {
        // Arrange
        var staleId = PlaylistId.New().ToString();

        // Act
        var result = SidebarPlaylistSelector.Select(Array.Empty<UserPlaylist>(), [staleId], maxCount: 5);

        // Assert
        Assert.Empty(result.Entries);
        Assert.Equal(0, result.HiddenCount);
        Assert.Empty(result.ValidPinnedIds);
        Assert.True(result.HasRemovedPinnedIds);
    }

    /// <summary>
    /// <see cref="SidebarPlaylistItemViewModel.UpdateFrom"/> により名称・曲数・ピン留め状態・選択状態および派生表示文言が更新されることを検証します
    /// </summary>
    [Fact]
    public void SidebarPlaylistItemViewModel_UpdateFrom呼出時_各プロパティと派生文言が同期更新されること()
    {
        // Arrange
        var now = new DateTime(2027, 1, 2, 10, 0, 0, DateTimeKind.Utc);
        var initial = CreatePlaylist("初期名", now, trackCount: 2);
        var updated = new UserPlaylist(initial.Id, "変更後名", [TrackId.New(), TrackId.New(), TrackId.New()], now.AddDays(-1), now.AddHours(1));
        var sut = new SidebarPlaylistItemViewModel(initial, isPinned: false, isSelected: false);

        // Act
        sut.UpdateFrom(updated, isPinned: true, isSelected: true);

        // Assert
        Assert.Equal("変更後名", sut.Name);
        Assert.Equal(3, sut.TrackCount);
        Assert.Equal("3 曲", sut.TrackCountText);
        Assert.True(sut.IsPinned);
        Assert.True(sut.IsSelected);
        Assert.Equal("ピン留めを解除", sut.PinMenuHeader);
        Assert.Equal("変更後名（ピン留め、3曲）", sut.AutomationName);
    }
}
