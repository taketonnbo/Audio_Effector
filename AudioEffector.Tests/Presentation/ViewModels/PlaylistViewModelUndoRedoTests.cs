using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="PlaylistViewModel"/> におけるプレイリスト編集 5 操作の Undo / Redo 動作を検証する単体テストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class PlaylistViewModelUndoRedoTests
{
    /// <summary>
    /// 名称変更の Undo / Redo が永続ストアと往復し、再生キューへ副作用を与えないことを検証します
    /// </summary>
    [Fact]
    public async Task RenamePlaylistCore_UndoとRedoで名称が往復し再生キューを変更しないこと()
    {
        // Arrange
        var (sut, undoRedo, playlistStore, _, audioMock, _) = CreateSut();
        var playlist = new UserPlaylist(PlaylistId.New(), "旧名");
        playlistStore[playlist.Id] = playlist;
        sut.UserPlaylists.Add(playlist);

        // Act: 名称変更 → Undo → Redo
        Assert.True(sut.RenamePlaylistCore(playlist, "新名"));
        Assert.Equal("新名", playlistStore[playlist.Id].Name);

        Assert.True((await undoRedo.UndoAsync()).Succeeded);
        Assert.Equal("旧名", playlistStore[playlist.Id].Name);

        Assert.True((await undoRedo.RedoAsync()).Succeeded);
        Assert.Equal("新名", playlistStore[playlist.Id].Name);

        // Assert: 再生キューは操作しない
        audioMock.VerifyNoOtherCalls();
    }

    /// <summary>
    /// プレイリスト削除の Undo で同一 PlaylistId とトラック順が復元され、Redo で再削除されることを検証します
    /// </summary>
    [Fact]
    public async Task DeletePlaylistAsync_Undoで同一ID復元されRedoで再削除されること()
    {
        // Arrange
        var (sut, undoRedo, playlistStore, trackStore, _, dialogMock) = CreateSut();
        dialogMock.Setup(d => d.ShowConfirmation(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DialogIcon>(), It.IsAny<DialogButtons>(), It.IsAny<bool>()))
            .Returns(true);

        var t1 = new Track { FilePath = @"C:\Music\a.mp3", Title = "A" };
        trackStore.Add(t1);
        var playlist = new UserPlaylist(PlaylistId.New(), "削除対象", [t1.Id]);
        playlistStore[playlist.Id] = playlist;
        sut.UserPlaylists.Add(playlist);

        // Act
        await sut.DeletePlaylistAsync(playlist);
        Assert.False(playlistStore.ContainsKey(playlist.Id));

        Assert.True((await undoRedo.UndoAsync()).Succeeded);
        Assert.True(playlistStore.ContainsKey(playlist.Id));
        Assert.Equal("削除対象", playlistStore[playlist.Id].Name);
        Assert.Equal(new[] { t1.Id }, playlistStore[playlist.Id].TrackIds);

        Assert.True((await undoRedo.RedoAsync()).Succeeded);
        Assert.False(playlistStore.ContainsKey(playlist.Id));
    }

    /// <summary>
    /// プレイリストへの追加で重複スキップされた既存曲が、Undo で誤って削除されないことを検証します
    /// </summary>
    [Fact]
    public async Task AddTracksToPlaylist_重複スキップされた既存曲がUndoで誤削除されないこと()
    {
        // Arrange
        var (sut, undoRedo, playlistStore, trackStore, _, _) = CreateSut();
        var tExisting = new Track { FilePath = @"C:\Music\exist.mp3", Title = "Exist" };
        var tNew = new Track { FilePath = @"C:\Music\new.mp3", Title = "New" };
        trackStore.AddRange([tExisting, tNew]);

        var playlist = new UserPlaylist(PlaylistId.New(), "追加テスト", [tExisting.Id]);
        playlistStore[playlist.Id] = playlist;
        sut.UserPlaylists.Add(playlist);

        // Act: 既存曲と新規曲を同時追加（tExisting は重複スキップ）
        sut.AddTracks(playlist, [tExisting, tNew]);
        Assert.Equal(new[] { tExisting.Id, tNew.Id }, playlistStore[playlist.Id].TrackIds);

        // Act: Undo → tNew のみ消え tExisting は残る
        Assert.True((await undoRedo.UndoAsync()).Succeeded);
        Assert.Equal(new[] { tExisting.Id }, playlistStore[playlist.Id].TrackIds);

        // Act: Redo → 再び 2 曲
        Assert.True((await undoRedo.RedoAsync()).Succeeded);
        Assert.Equal(new[] { tExisting.Id, tNew.Id }, playlistStore[playlist.Id].TrackIds);
    }

    /// <summary>
    /// 外部削除済みのプレイリストに対する Undo がクラッシュせず安全に失敗することを検証します
    /// </summary>
    [Fact]
    public async Task RenamePlaylistCore_外部削除後のUndoがクラッシュせず安全に失敗すること()
    {
        // Arrange
        var (sut, undoRedo, playlistStore, _, _, _) = CreateSut();
        var playlist = new UserPlaylist(PlaylistId.New(), "A");
        playlistStore[playlist.Id] = playlist;
        sut.UserPlaylists.Add(playlist);

        Assert.True(sut.RenamePlaylistCore(playlist, "B"));
        playlistStore.Remove(playlist.Id); // 外部（MCP 等）による削除を模擬

        // Act
        UndoRedoExecutionResult result = await undoRedo.UndoAsync();

        // Assert
        Assert.True(result.Executed);
        Assert.False(result.Succeeded);
        Assert.Equal(0, undoRedo.UndoCount);
        Assert.Equal(0, undoRedo.RedoCount);
    }

    /// <summary>
    /// 外部更新で UI が古い状態のまま削除・追加しても、最新永続スナップショット復元および末尾 ChangedCount 差分で誤削除しないことを検証します
    /// </summary>
    [Fact]
    public async Task 外部更新によるUIズレ時_削除Undoと追加Undoがディスク正本と整合すること()
    {
        // Arrange
        var (sut, undoRedo, playlistStore, trackStore, _, dialogMock) = CreateSut();
        dialogMock.Setup(d => d.ShowConfirmation(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DialogIcon>(), It.IsAny<DialogButtons>(), It.IsAny<bool>()))
            .Returns(true);

        var tExternal = new Track { FilePath = @"C:\Music\ext.mp3", Title = "Ext" };
        var tNew = new Track { FilePath = @"C:\Music\new2.mp3", Title = "New2" };
        trackStore.AddRange([tExternal, tNew]);

        var uiPlaylist = new UserPlaylist(PlaylistId.New(), "旧タイトル");
        var diskPlaylist = new UserPlaylist(uiPlaylist.Id, "外部更新済み", [tExternal.Id]);
        playlistStore[uiPlaylist.Id] = diskPlaylist;
        sut.UserPlaylists.Add(uiPlaylist);

        // Act: UI に未反映の tExternal と新規 tNew を追加 → Undo で tNew のみ削除されること
        sut.AddTracks(uiPlaylist, [tExternal, tNew]);
        Assert.Equal(new[] { tExternal.Id, tNew.Id }, playlistStore[uiPlaylist.Id].TrackIds);
        Assert.True((await undoRedo.UndoAsync()).Succeeded);
        Assert.Equal(new[] { tExternal.Id }, playlistStore[uiPlaylist.Id].TrackIds);

        // Act: UI キャッシュが古いまま削除 → Undo で外部更新済みタイトルと tExternal が復元されること
        await sut.DeletePlaylistAsync(uiPlaylist);
        Assert.True((await undoRedo.UndoAsync()).Succeeded);
        Assert.Equal("外部更新済み", playlistStore[uiPlaylist.Id].Name);
        Assert.Equal(new[] { tExternal.Id }, playlistStore[uiPlaylist.Id].TrackIds);
    }

    /// <summary>
    /// 曲順並び替えの Undo / Redo が往復し、外部変更で対象トラック位置が変わっていた場合は誤移動せず安全に失敗することを検証します
    /// </summary>
    [Fact]
    public async Task ReorderTrackAsync_UndoとRedoが往復し外部変更時は安全に失敗すること()
    {
        // Arrange
        var (sut, undoRedo, playlistStore, trackStore, _, _) = CreateSut();
        var t1 = new Track { FilePath = @"C:\Music\1.mp3", Title = "1" };
        var t2 = new Track { FilePath = @"C:\Music\2.mp3", Title = "2" };
        var t3 = new Track { FilePath = @"C:\Music\3.mp3", Title = "3" };
        trackStore.AddRange([t1, t2, t3]);

        var playlist = new UserPlaylist(PlaylistId.New(), "並替テスト", [t1.Id, t2.Id, t3.Id]);
        playlistStore[playlist.Id] = playlist;
        sut.UserPlaylists.Add(playlist);
        await sut.SelectPlaylistAsync(playlist);

        // Act: 0 -> 2（t1 を末尾へ）
        Assert.True(await sut.ReorderTrackAsync(0, 2));
        Assert.Equal(new[] { t2.Id, t3.Id, t1.Id }, playlistStore[playlist.Id].TrackIds);

        Assert.True((await undoRedo.UndoAsync()).Succeeded);
        Assert.Equal(new[] { t1.Id, t2.Id, t3.Id }, playlistStore[playlist.Id].TrackIds);

        Assert.True((await undoRedo.RedoAsync()).Succeeded);
        Assert.Equal(new[] { t2.Id, t3.Id, t1.Id }, playlistStore[playlist.Id].TrackIds);

        // 外部で先頭へ曲挿入 → Undo で別トラックを誤移動させない
        var tExt = new Track { FilePath = @"C:\Music\ext3.mp3", Title = "Ext3" };
        playlistStore[playlist.Id].ReplaceTracks([tExt.Id, t2.Id, t3.Id, t1.Id]);
        UndoRedoExecutionResult failed = await undoRedo.UndoAsync();
        Assert.False(failed.Succeeded);
        Assert.Equal(new[] { tExt.Id, t2.Id, t3.Id, t1.Id }, playlistStore[playlist.Id].TrackIds);
    }

    /// <summary>
    /// 無変化操作（同名リネーム・全曲重複追加・削除結果 null）が Undo 履歴へ記録されないことを検証します
    /// </summary>
    [Fact]
    public async Task 無変化操作はUndo履歴に記録されないこと()
    {
        // Arrange
        var (sut, undoRedo, playlistStore, trackStore, _, dialogMock) = CreateSut();
        dialogMock.Setup(d => d.ShowConfirmation(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DialogIcon>(), It.IsAny<DialogButtons>(), It.IsAny<bool>()))
            .Returns(true);

        var t1 = new Track { FilePath = @"C:\Music\dup.mp3", Title = "Dup" };
        trackStore.Add(t1);
        var playlist = new UserPlaylist(PlaylistId.New(), "そのまま", [t1.Id]);
        playlistStore[playlist.Id] = playlist;
        sut.UserPlaylists.Add(playlist);

        // Act
        sut.RenamePlaylistCore(playlist, "そのまま");
        sut.AddTracks(playlist, [t1]);
        playlistStore.Remove(playlist.Id);
        await sut.DeletePlaylistAsync(playlist);

        // Assert
        Assert.Equal(0, undoRedo.UndoCount);
    }

    private static (
        PlaylistViewModel Sut,
        UndoRedoService UndoRedo,
        Dictionary<PlaylistId, UserPlaylist> PlaylistStore,
        List<Track> TrackStore,
        Mock<IAudioService> AudioMock,
        Mock<IDialogService> DialogMock) CreateSut()
    {
        var playlistStore = new Dictionary<PlaylistId, UserPlaylist>();
        var trackStore = new List<Track>();

        var playlistRepo = new Mock<IPlaylistRepository>();
        playlistRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => playlistStore.Values.Select(p => new UserPlaylist(p.Id, p.Name, p.TrackIds.ToList(), p.CreatedAt, p.UpdatedAt)).ToList());
        playlistRepo.Setup(r => r.SaveAsync(It.IsAny<UserPlaylist>(), It.IsAny<CancellationToken>()))
            .Callback<UserPlaylist, CancellationToken>((p, _) => playlistStore[p.Id] = new UserPlaylist(p.Id, p.Name, p.TrackIds.ToList(), p.CreatedAt, p.UpdatedAt))
            .Returns(Task.CompletedTask);
        playlistRepo.Setup(r => r.DeleteAndReturnAsync(It.IsAny<PlaylistId>(), It.IsAny<CancellationToken>()))
            .Returns<PlaylistId, CancellationToken>((id, _) =>
            {
                if (!playlistStore.Remove(id, out UserPlaylist? removed))
                {
                    return Task.FromResult<UserPlaylist?>(null);
                }

                return Task.FromResult<UserPlaylist?>(removed);
            });
        playlistRepo.Setup(r => r.UpdateAsync(It.IsAny<PlaylistId>(), It.IsAny<Func<UserPlaylist, bool>>(), It.IsAny<CancellationToken>()))
            .Returns<PlaylistId, Func<UserPlaylist, bool>, CancellationToken>((id, update, _) =>
            {
                if (!playlistStore.TryGetValue(id, out UserPlaylist? current))
                {
                    return Task.FromResult<UserPlaylist?>(null);
                }

                update(current);
                return Task.FromResult<UserPlaylist?>(new UserPlaylist(current.Id, current.Name, current.TrackIds.ToList(), current.CreatedAt, current.UpdatedAt));
            });

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => trackStore.ToList());

        var favRepo = new Mock<IFavoriteRepository>();
        favRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        var metadata = new Mock<IMetadataExtractor>();
        var eventBus = new InMemoryEventBus();
        var audioMock = new Mock<IAudioService>();
        var dialogMock = new Mock<IDialogService>();
        var toastMock = new Mock<IToastService>();
        var undoRedo = new UndoRedoService();

        var playlistService = new PlaylistApplicationService(playlistRepo.Object, trackRepo.Object, eventBus, favRepo.Object);
        var libraryService = new LibraryApplicationService(trackRepo.Object, favRepo.Object, metadata.Object, eventBus);
        var sut = new PlaylistViewModel(
            playlistService,
            libraryService,
            audioMock.Object,
            eventBus,
            dialogMock.Object,
            toastMock.Object,
            uiDispatcher: ImmediateUiDispatcher.Instance,
            undoRedoService: undoRedo);

        return (sut, undoRedo, playlistStore, trackStore, audioMock, dialogMock);
    }
}
