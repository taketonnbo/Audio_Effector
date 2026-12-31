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
using AudioEffector.Presentation.ViewModels;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="LibraryViewModel.ToggleFavorite"/> の Undo / Redo 動作・冪等非記録・全画面同期・再生キュー非破壊を検証する単体テストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class LibraryViewModelUndoRedoTests
{
    /// <summary>
    /// お気に入り登録・解除の Undo / Redo で永続ストア・共有 TrackItem・イベント通知が往復し、再生キューへ副作用がないことを検証します
    /// </summary>
    [Fact]
    public async Task ToggleFavorite_登録と解除のUndoとRedoが往復し全画面同期されること()
    {
        // Arrange
        var (sut, undoRedo, favoriteStore, audioMock) = CreateSut();
        var track = new Track { FilePath = @"C:\Music\fav.mp3", Title = "Fav" };
        sut.Tracks.Add(track);
        var sharedItem = sut.GetOrCreateTrackItem(track);
        int toggledCount = 0;
        sut.FavoriteToggled += _ => toggledCount++;

        // Act: 登録 → Undo → Redo
        sut.ToggleFavorite(sharedItem);
        Assert.True(track.IsFavorite);
        Assert.True(favoriteStore.ContainsKey(track.Id));
        Assert.Equal(1, undoRedo.UndoCount);

        UndoRedoExecutionResult undoResult = await undoRedo.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.False(track.IsFavorite);
        Assert.False(favoriteStore.ContainsKey(track.Id));
        Assert.False(sharedItem.IsFavorite);

        UndoRedoExecutionResult redoResult = await undoRedo.RedoAsync();
        Assert.True(redoResult.Succeeded);
        Assert.True(track.IsFavorite);
        Assert.True(favoriteStore.ContainsKey(track.Id));
        Assert.True(sharedItem.IsFavorite);

        Assert.Equal(3, toggledCount);
        audioMock.VerifyNoOtherCalls();
    }

    /// <summary>
    /// 永続化で状態変化が発生しなかった場合（SetFavoriteStateAsync が false 返却）、Undo 履歴へ記録されないことを検証します
    /// </summary>
    [Fact]
    public void ToggleFavorite_状態変化がない場合はUndo履歴に記録されないこと()
    {
        // Arrange
        var (sut, undoRedo, favoriteStore, _) = CreateSut();
        var track = new Track { FilePath = @"C:\Music\dup.mp3", Title = "Dup" };
        // 既に永続ストア上でお気に入り済みの状態を模擬（UI だけ false でズレているケース）
        favoriteStore[track.Id] = FavoriteTrackEntry.FromTrack(track);
        sut.Tracks.Add(track);

        // Act
        sut.ToggleFavorite(track);

        // Assert: SetFavoriteStateAsync が false を返すため履歴未登録
        Assert.Equal(0, undoRedo.UndoCount);
    }

    private static (
        LibraryViewModel Sut,
        UndoRedoService UndoRedo,
        Dictionary<TrackId, FavoriteTrackEntry> FavoriteStore,
        Mock<IAudioService> AudioMock) CreateSut()
    {
        var favoriteStore = new Dictionary<TrackId, FavoriteTrackEntry>();
        var trackRepo = new Mock<ITrackRepository>();
        trackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());

        var favRepo = new Mock<IFavoriteRepository>();
        favRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => favoriteStore.Values.ToList());
        favRepo.Setup(r => r.ContainsAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .Returns<TrackId, CancellationToken>((id, _) => Task.FromResult(favoriteStore.ContainsKey(id)));
        favRepo.Setup(r => r.AddAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .Callback<TrackId, CancellationToken>((id, _) => favoriteStore[id] = new FavoriteTrackEntry(id, string.Empty, DateTime.UtcNow))
            .Returns(Task.CompletedTask);
        favRepo.Setup(r => r.RemoveAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .Callback<TrackId, CancellationToken>((id, _) => favoriteStore.Remove(id))
            .Returns(Task.CompletedTask);

        var metadata = new Mock<IMetadataExtractor>();
        var eventBus = new InMemoryEventBus();
        var libraryService = new LibraryApplicationService(trackRepo.Object, favRepo.Object, metadata.Object, eventBus);
        var audioMock = new Mock<IAudioService>();
        var settingsMock = new Mock<ISettingsService>();
        var undoRedo = new UndoRedoService();

        var sut = new LibraryViewModel(
            libraryService,
            audioMock.Object,
            settingsMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: null,
            undoRedoService: undoRedo);

        return (sut, undoRedo, favoriteStore, audioMock);
    }
}
